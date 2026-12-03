using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.XAML;

#pragma warning disable IDE0130
namespace Avalonia.Data;
#pragma warning restore IDE0130

public sealed partial class Binding
{
    /// <summary>
    /// Instance of a binding for specific control and its property.
    /// Maintains weak references to the root and target controls to leave them GC-able,
    /// and subscribes to property changes along the binding path.
    /// </summary>
    private sealed class BindingExpression
    {
        private const int MaxResolutionDepth = 20;

        private readonly WeakReference<Control> _target;
        private readonly PropertyInfo _targetProperty;
        private readonly bool _bindsDataContext;
        private readonly string? _elementName;
        private NameScope? _nameScope;
        private Control? _elementSource;
        private readonly string[] _path;
        private readonly WeakPropertyChangedHandler?[] _subscriptions;
        private readonly WeakDataContextChangedHandler _dataContextChangedHandler;
        private WeakNameScopeCompletedHandler? _nameScopeCompletedHandler;

        /// <summary>
        /// Current depth of property resolution through <see cref="_path"/> and <see cref="_elementName"/>.
        /// Used to limit re-entry calls to <see cref="Refresh"/>,
        /// avoiding stack overflow when a source getter changes the context and requests another refresh.
        /// </summary>
        private int _currentResolutionDepth;

        /// <summary> C-tor. </summary>
        /// <param name="target"> Target control - the one whos property should be bound. </param>
        /// <param name="targetProperty"> Property to be bound. </param>
        /// <param name="path">
        /// Path, starting with the target's data context or the named element, separated with '.' character.
        /// </param>
        /// <param name="elementName">
        /// The name of an explicit source control, if specified.
        /// Works in pair with <paramref cref="nameScope"/>.
        /// </param>
        /// <param name="nameScope">
        /// The name scope containing the explicit source, if specified.
        /// Works in pair with <paramref cref="elementName"/>.
        /// </param>
        public BindingExpression(Control target, PropertyInfo targetProperty, string? path, string? elementName, NameScope? nameScope)
        {
            if ((elementName == null) != (nameScope == null))
                throw new ArgumentException("ElementName and name scope must either both be provided or both be null.");

            _target = new WeakReference<Control>(target);
            _targetProperty = targetProperty;
            _elementName = elementName;
            _nameScope = nameScope;
            _bindsDataContext = targetProperty.DeclaringType == typeof(Control)
                                && targetProperty.Name == nameof(Control.DataContext);
            const char pathSeparator = '.';
            _path = string.IsNullOrWhiteSpace(path)
                ? []
                : path.Split(pathSeparator);

            foreach (var section in _path)
            {
                if (string.IsNullOrWhiteSpace(section))
                {
                    throw new ArgumentException(
                        "Provided path contains empty segments - please provide correct full path to target property.",
                        nameof(path)
                    );
                }
            }
            
            _subscriptions = new WeakPropertyChangedHandler?[_path.Length];
            _dataContextChangedHandler = new WeakDataContextChangedHandler(this);
        }

        /// <summary>
        /// Attaches the binding and attempts to resolve its initial value.
        /// Returns whether the value could be resolved; the value may be null.
        /// </summary>
        public bool TryAttach(out object? initialValue)
        {
            initialValue = null;
            if (!_target.TryGetTarget(out var target))
                return false;

            if (_nameScope != null)
            {
                // Bindings are applied as xaml gets constructed,
                // so in case the name scope may not be completed yet,
                // we need to wait for it to complete before we can resolve the element
                if (!_nameScope.IsCompleted)
                {
                    _nameScopeCompletedHandler = new WeakNameScopeCompletedHandler(this);
                    _nameScope.OnCompleted += _nameScopeCompletedHandler.Handle;
                    return false;
                }

                ResolveNamedElement(_nameScope);
            }
            else if (_bindsDataContext)
                target.OnInheritedDataContextChanged += _dataContextChangedHandler.HandleInherited;
            else
                target.PropertyChanged += _dataContextChangedHandler.HandlePropertyChanged;

            if (_currentResolutionDepth > MaxResolutionDepth)
            {
                throw new BindingResolutionLimitException(
                    $"Binding path '{string.Join(".", _path)}' exceeded {MaxResolutionDepth} nested resolutions."
                );
            }

            _currentResolutionDepth++;
            try
            {
                return TryResolveValue(target, out initialValue);
            }
            finally
            {
                _currentResolutionDepth--;
            }
        }

        private void ResolveNamedElement(NameScope scope)
        {
            _elementSource = scope.Find(_elementName!)
                             ?? throw new InvalidOperationException($"Unable to find binding element '{_elementName}'.");
            _nameScope = null;
        }

        /// <summary>
        /// Refreshes the binding by resolving the value
        /// and setting it to the target property.
        /// </summary>
        private void Refresh(WeakPropertyChangedHandler? invokeByHandler = null, INotifyPropertyChanged? changedSource = null)
        {
            if (!_target.TryGetTarget(out var target) || target.Disposed)
            {
                if (target != null)
                    Unsubscribe(target);

                ClearSubscriptions();
                return;
            }

            var startIndex = 0;
            // if we are refreshing because some source in the path has changed,
            // we need to check if any earlier segment has become unobservable,
            if (changedSource != null)
            {
                startIndex = _subscriptions.IndexOf(invokeByHandler);
                for (var index = 0; index < startIndex; index++)
                {
                    if (_subscriptions[index]?.HasSource == true)
                        continue;

                    // An unobservable earlier segment may have changed without a notification.
                    startIndex = 0;
                    changedSource = null;
                    break;
                }
            }

            if (_currentResolutionDepth > MaxResolutionDepth)
            {
                throw new BindingResolutionLimitException(
                    $"Binding path '{string.Join(".", _path)}' exceeded {MaxResolutionDepth} nested resolutions."
                );
            }

            _currentResolutionDepth++;
            try
            {
                var resolved = TryResolveValue(target, out var value, startIndex, changedSource);
                if (target.Disposed)
                {
                    // Drop it, it is already dead.
                    // Could happen if some getter calls lead to calling Dispose, for some reason.
                    Unsubscribe(target);
                    ClearSubscriptions();
                    return;
                }

                if (resolved)
                {
                    // TODO: reflection-based is roughly 2-8 ns compared to usual ~0.2 for inlined property set,
                    // maybe better add compiled expression for each binding to avoid reflection overhead?
                    try
                    {
                        _targetProperty.SetValue(target, value);
                    }
                    catch (TargetInvocationException e) when (e.InnerException is BindingResolutionLimitException)
                    {
                        ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                    }
                }
                else if (_bindsDataContext && _elementName == null && !(target.Parent?.HasDataContext ?? false))
                    target.DataContext = null;
            }
            finally
            {
                _currentResolutionDepth--;
            }
        }

        private sealed class BindingResolutionLimitException(string message) : InvalidOperationException(message);

        /// <summary>
        /// Clears subscriptions. Is being disposed or binding path cannot be resolved.
        /// </summary>
        private void Unsubscribe(Control target)
        {
            if (_elementName != null)
            {
                if (_nameScope != null && _nameScopeCompletedHandler != null)
                    _nameScope.OnCompleted -= _nameScopeCompletedHandler.Handle;

                return;
            }

            if (_bindsDataContext)
                target.OnInheritedDataContextChanged -= _dataContextChangedHandler.HandleInherited;
            else
                target.PropertyChanged -= _dataContextChangedHandler.HandlePropertyChanged;
        }

        /// <summary>
        /// Resolves the binding path from its source or from a changed path segment.
        /// Returns false when fails to extract value for some reason.
        /// </summary>
        /// <param name="target"> Control, on which property should be SET by binding. </param>
        /// <param name="value"> Resolved value of binding target property. </param>
        /// <param name="startIndex">
        /// Index inside <see cref="_path"/>, subscription from which triggered request to resolve value.
        /// </param>
        /// <param name="changedSource">
        /// Source of change event, which triggered request to resolve value.
        /// </param>
        /// <returns>
        /// True if value was successfully resolved, false if there were problems during process,
        /// and there is no valid value extracted.
        /// </returns>
        private bool TryResolveValue(
            Control target,
            out object? value,
            int startIndex = 0,
            INotifyPropertyChanged? changedSource = null
        )
        {
            var contextControl = _bindsDataContext ? target.Parent : target;
            value = changedSource ?? (_elementName != null ? _elementSource : contextControl?.DataContext);
            // iterate over the remaining path segments, subscribing to property changes along the way
            for (var index = startIndex; index < _path.Length; index++)
            {
                var segment = _path[index];
                if (value == null)
                {
                    // No source object is available for this segment or the remaining segments.
                    ClearSubscriptionsFrom(index);
                    var sourcePropertyType = _targetProperty.PropertyType;
                    return !sourcePropertyType.IsValueType || Nullable.GetUnderlyingType(sourcePropertyType) != null;
                }

                // do the subscriby thingy
                if (value is INotifyPropertyChanged notifier)
                {
                    var handler = _subscriptions[index] ??= new WeakPropertyChangedHandler(this, segment);
                    handler.SetSource(notifier);
                }
                else
                    _subscriptions[index]?.SetSource(null);

                if (!TryReadSegment(value, segment, index, out value))
                    return false;
            }

            var targetType = _targetProperty.PropertyType;
            var nullableTargetType = Nullable.GetUnderlyingType(targetType);
            if (value == null)
            {
                // value type and not nullable - cannot assign null to it
                if (targetType.IsValueType && nullableTargetType == null)
                {
                    Debug.Fail(
                        $"Binding path '{string.Join(".", _path)}' resolved to null, which cannot be assigned to "
                        + $"{_targetProperty.DeclaringType?.FullName}.{_targetProperty.Name} ({targetType.FullName})."
                    );
                    return false;
                }
            }
            // is not castable - lets not throw exceptions on release.
            else if (!(nullableTargetType ?? targetType).IsInstanceOfType(value))
            {
                Debug.Fail(
                    $"Binding path '{string.Join(".", _path)}' resolved to {value.GetType().FullName}, which cannot be "
                    + $"assigned to {_targetProperty.DeclaringType?.FullName}.{_targetProperty.Name} ({targetType.FullName})."
                );
                return false;
            }

            return true;
        }

        private bool TryReadSegment(object source, string segment, int index, out object? value)
        {
            value = source;
            var sourceType = source.GetType();
            var sourceProperty = sourceType.GetProperty(segment, BindingFlags.Instance | BindingFlags.Public);
            var sourceField = sourceProperty == null
                ? sourceType.GetField(segment, BindingFlags.Instance | BindingFlags.Public)
                : null;
            if ((sourceProperty == null && sourceField == null)
                || (sourceProperty != null && (!sourceProperty.CanRead || sourceProperty.GetIndexParameters().Length != 0)))
            {
                ClearSubscriptionsFrom(index);
                Debug.Fail($"Unable to read binding path segment '{segment}' from {sourceType.FullName}.");
                return false;
            }

            if (sourceProperty == null)
            {
                value = sourceField!.GetValue(source);
                return true;
            }

            try
            {
                value = sourceProperty.GetValue(source);
            }
            catch (TargetInvocationException e) when (e.InnerException is BindingResolutionLimitException)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
            catch
            {
                ClearSubscriptionsFrom(index + 1);
                return false;
            }

            return true;
        }

        private void ClearSubscriptions()
        {
            ClearSubscriptionsFrom(0);
        }

        private void ClearSubscriptionsFrom(int startIndex)
        {
            for (var i = startIndex; i < _subscriptions.Length; i++)
            {
                _subscriptions[i]?.SetSource(null);
            }
        }

        /// <summary>
        /// Weak-reference-bound handler for <see cref="NameScope.OnCompleted"/> event.
        /// Is used when binding is applied to a control with <see cref="Binding.ElementName"/> specified,
        /// and the name scope is not yet completed, so we need to wait for it to complete before we can resolve the element.
        /// </summary>
        private sealed class WeakNameScopeCompletedHandler(BindingExpression binding)
        {
            private readonly WeakReference<BindingExpression> _binding = new(binding);

            public void Handle(NameScope scope)
            {
                if (_binding.TryGetTarget(out var binding)
                    && binding._target.TryGetTarget(out var target)
                    && !target.Disposed)
                {
                    binding.ResolveNamedElement(scope);
                    binding.Refresh();
                }
            }
        }

        /// <summary>
        /// Weakly handles changes to a control's data context or its inherited context.
        /// </summary>
        /// <param name="binding">The BindingExpression instance to associate with the handler. Cannot be null.</param>
        private sealed class WeakDataContextChangedHandler(BindingExpression binding)
        {
            private readonly WeakReference<BindingExpression> _binding = new(binding);

            /// <summary>
            /// Handles changes to the target's effective data context.
            /// </summary>
            public void HandlePropertyChanged(object? sender, PropertyChangedEventArgs args)
            {
                if (sender is not Control target)
                    return;

                if (!_binding.TryGetTarget(out var binding))
                    target.PropertyChanged -= HandlePropertyChanged;
                else if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(Control.DataContext))
                    binding.Refresh();
            }

            /// <summary>
            /// Handles changes to the context inherited from the parent.
            /// </summary>
            public void HandleInherited(Control target)
            {
                if (_binding.TryGetTarget(out var binding))
                    binding.Refresh();
                else
                    target.OnInheritedDataContextChanged -= HandleInherited;
            }
        }

        /// <summary>
        /// <see cref="INotifyPropertyChanged"/> handler, system will use one for each segment in binding property path.
        /// </summary>
        private sealed class WeakPropertyChangedHandler
        {
            private readonly WeakReference<BindingExpression> _binding;
            private readonly string _propertyName;
            private readonly PropertyChangedEventHandler _handler;
            private INotifyPropertyChanged? _source;

            public bool HasSource => _source != null;

            /// <summary>
            /// Creates handler, which will be waiting for <see cref="SetSource"/> call to subscribe for event.
            /// </summary>
            /// <param name="binding"> Binding instance for which we will be tracking event. </param>
            /// <param name="propertyName"> Property name, to which event handler should react. </param>
            public WeakPropertyChangedHandler(BindingExpression binding, string propertyName)
            {
                _binding = new WeakReference<BindingExpression>(binding);
                _propertyName = propertyName;
                _handler = Handle;
            }

            /// <summary> Sets source of property. Used when parts of binding path gets changed.</summary>
            public void SetSource(INotifyPropertyChanged? source)
            {
                if (ReferenceEquals(_source, source))
                    return;

                if (_source != null)
                    _source.PropertyChanged -= _handler;

                _source = source;

                if (_source != null)
                    _source.PropertyChanged += _handler;
            }

            /// <summary>
            /// If binding is still alive, refreshes it, forcing value to be set.
            /// Reacts to property change events with both empty <see cref="PropertyChangedEventArgs.PropertyName"/>
            /// and properly expected value (<see cref="_propertyName"/>).
            /// </summary>
            private void Handle(object? sender, PropertyChangedEventArgs args)
            {
                if (_binding.TryGetTarget(out var binding))
                {
                    if (_source != null &&
                        (string.IsNullOrEmpty(args.PropertyName) ||
                         string.Equals(args.PropertyName, _propertyName, StringComparison.Ordinal)))
                    {
                        binding.Refresh(this, _source);
                    }
                }
                else if (sender is INotifyPropertyChanged source)
                {
                    source.PropertyChanged -= _handler;
                    if (ReferenceEquals(_source, source))
                        _source = null;
                }
            }
        }
    }
}
