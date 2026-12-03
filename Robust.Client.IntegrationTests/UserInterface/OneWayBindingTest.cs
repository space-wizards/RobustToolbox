using Avalonia.Data;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.XAML;
using Robust.Client.UserInterface.XAML.Proxy;
using Robust.Shared.IoC;
using Robust.UnitTesting;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Robust.Shared.Analyzers;

namespace Robust.Client.IntegrationTests.UserInterface;

[TestFixture, TestOf(typeof(Binding))]
public sealed class OneWayBindingTest : RobustUnitTest
{
    public override UnitTestProject Project => UnitTestProject.Client;

    protected override void OverrideIoC()
    {
        base.OverrideIoC();

        IoCManager.Register<IXamlProxyManager, XamlProxyManagerStub>(overwrite: true);
    }

    [Test]
    public void Binding_SourcePropertyOrDataContextChanges_UpdatesTarget()
    {
        var root = new Control { DataContext = new TestViewModel("first") };
        var label = new Label();
        root.AddChild(label);
        var binding = new Binding { Path = nameof(TestViewModel.Text) };

        label.Text = (string?) binding.ProvideValue(new StubServiceProvider(root, label, nameof(Label.Text)));
        Assert.That(label.Text, Is.EqualTo("first"));

        ((TestViewModel) root.DataContext!).Text = "updated";
        Assert.That(label.Text, Is.EqualTo("updated"));

        root.DataContext = new TestViewModel("replacement");
        Assert.That(label.Text, Is.EqualTo("replacement"));
    }

    [Test]
    public void Binding_FieldSourceAndContextReplacement_UpdatesWithoutTrackingFieldMutation()
    {
        var source = new TestFieldViewModel(5);
        var root = new Control { DataContext = source };
        var target = new TestBindingControl();
        root.AddChild(target);

        target.Value = (int) new Binding(nameof(TestFieldViewModel.Value))
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;
        Assert.That(target.Value, Is.EqualTo(5));
        source.Value = 12;
        Assert.That(target.Value, Is.EqualTo(5));
        root.DataContext = new TestFieldViewModel(27);
        Assert.That(target.Value, Is.EqualTo(27));
    }

    [Test]
    public void Binding_NonNotifyingFieldBeforeObservableProperty_RechecksAndUpdatesSubscriptions()
    {
        var oldChild = new TestNumberViewModel(5);
        var source = CreateFieldParent(oldChild);
        var root = new Control { DataContext = source };
        var target = new TestBindingControl();
        root.AddChild(target);

        target.Value = (int) new Binding($"{nameof(TestFieldParent<>.Child)}.{nameof(TestNumberViewModel.Value)}")
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;
        Assert.That(target.Value, Is.EqualTo(5));
        var replacement = new TestNumberViewModel(12);
        source.Child = replacement;
        Assert.That(target.Value, Is.EqualTo(5));
        oldChild.Value = 99;
        Assert.That(target.Value, Is.EqualTo(12));
        Assert.That(oldChild.SubscriptionRemoves, Is.EqualTo(1));
        replacement.Value = 27;
        Assert.That(target.Value, Is.EqualTo(27));
    }

    [Test]
    public void Binding_ObservableFieldAfterProperty_TracksNotificationsAndReplacement()
    {
        var child = new TestNotifyingFieldViewModel(5);
        var root = new Control { DataContext = CreateParent(child) };
        var target = new TestBindingControl();
        root.AddChild(target);

        target.Value = (int) new Binding($"{nameof(TestParent<>.Child)}.{nameof(TestNotifyingFieldViewModel.Value)}")
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;
        Assert.That(target.Value, Is.EqualTo(5));
        child.SetValue(12);
        Assert.That(target.Value, Is.EqualTo(12));
        var replacement = new TestNotifyingFieldViewModel(27);
        root.DataContext = CreateParent(replacement);
        Assert.That(target.Value, Is.EqualTo(27));
        child.SetValue(99);
        Assert.That(target.Value, Is.EqualTo(27));
        replacement.SetValue(30);
        Assert.That(target.Value, Is.EqualTo(30));
    }

    [Test]
    public void Binding_PropertyAndFieldShareName_PrefersProperty()
    {
        var root = new Control { DataContext = new TestFieldHidingProperty() };
        var target = new Label();
        root.AddChild(target);

        target.Text = (string?) new Binding(nameof(TestFieldHidingProperty.Value))
            .ProvideValue(new StubServiceProvider(root, target, nameof(Label.Text)));
        Assert.That(target.Text, Is.EqualTo("property"));
    }

    [Test]
    public void Binding_TargetPropertyChanged_RefreshesOnlyForDataContextOrAllProperties()
    {
        var viewModel = new TestNumberViewModel(5);
        var root = new Control { DataContext = viewModel };
        var target = new TestBindingControl();
        root.AddChild(target);

        target.Value = (int) new Binding(nameof(TestNumberViewModel.Value))
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;

        target.RaisePropertyChanged("Other");
        Assert.That(viewModel.ValueReads, Is.EqualTo(1));
        target.RaisePropertyChanged(string.Empty);
        Assert.That(viewModel.ValueReads, Is.EqualTo(2));
    }

    [Test]
    public void Binding_TargetReimplementsPropertyChanged_TracksControlDataContext()
    {
        var root = new Control { DataContext = new TestNumberViewModel(5) };
        var target = new TestReimplementedNotifierControl();
        root.AddChild(target);
        // binding to control without own datacontext redirects it to parent data-context
        target.Value = (int) new Binding(nameof(TestNumberViewModel.Value))
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestReimplementedNotifierControl.Value)))!;

        root.DataContext = new TestNumberViewModel(12);
        Assert.That(target.Value, Is.EqualTo(12));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void Binding_EmptyPath_TracksDataContext(string? path)
    {
        var root = new Control();
        var target = new TestWithElementNameControl();
        root.AddChild(target);
        var binding = new Binding { Path = path };

        target.Value = binding.ProvideValue(new StubServiceProvider(root, target, nameof(TestWithElementNameControl.Value)));
        Assert.That(target.Value, Is.Null);

        var context = new TestViewModel("first");
        root.DataContext = context;
        Assert.That(target.Value, Is.SameAs(context));

        var replacement = new TestViewModel("replacement");
        root.DataContext = replacement;
        Assert.That(target.Value, Is.SameAs(replacement));

        root.DataContext = null;
        Assert.That(target.Value, Is.Null);
    }

    [Test]
    public void Binding_DataContextInitiallyMissing_UpdatesWhenContextIsSet()
    {
        var root = new Control();
        var target = new TestBindingControl { Value = 42 };
        root.AddChild(target);
        var binding = new Binding { Path = nameof(TestNumberViewModel.Value) };

        target.Value = (int) binding.ProvideValue(
            new StubServiceProvider(root, target, nameof(TestBindingControl.Value))
        )!;
        Assert.That(target.Value, Is.EqualTo(42));

        var viewModel = new TestNumberViewModel(5);
        root.DataContext = viewModel;
        Assert.That(target.Value, Is.EqualTo(5));

        viewModel.Value = 12;
        Assert.That(target.Value, Is.EqualTo(12));
    }

    // TODO: Should we add logging for incompatible bindings and check the logs in this test?
    /*
    [Test]
    public void Binding_EmptyPathInitiallyIncompatible_UpdatesWhenContextBecomesCompatible()
    {
        var root = new Control { DataContext = "not a number" };
        var target = new TestBindingControl { Value = 42 };
        root.AddChild(target);

        target.Value = (int) new Binding().ProvideValue(
            new TestServices(root, target, nameof(TestBindingControl.Value)))!;
        Assert.That(target.Value, Is.EqualTo(42));

        root.DataContext = 5;
        Assert.That(target.Value, Is.EqualTo(5));
    }
    */

    [Test]
    public void Binding_EmptyPathWithExistingDataContext_ReturnsContext()
    {
        var context = new TestViewModel("first");
        var root = new Control { DataContext = context };
        var target = new TestWithElementNameControl();
        root.AddChild(target);

        var value = new Binding().ProvideValue(new StubServiceProvider(root, target, nameof(TestWithElementNameControl.Value)));
        Assert.That(value, Is.SameAs(context));
    }

    [Test]
    public void Binding_DataContextMissing_DoesNotUseRootCodeBehind()
    {
        var root = new TestRoot { Text = "root value" };
        var label = new Label();
        root.AddChild(label);
        var binding = new Binding { Path = nameof(TestRoot.Text) };

        label.Text = (string?) binding.ProvideValue(new StubServiceProvider(root, label, nameof(Label.Text)));
        Assert.That(label.Text, Is.Null.Or.Empty);

        root.Text = "updated root value";
        Assert.That(label.Text, Is.Null.Or.Empty);

        root.DataContext = new TestViewModel("context value");
        Assert.That(label.Text, Is.EqualTo("context value"));
    }

    [Test]
    public void Binding_TypedPropertyAndSourceChanges_UpdatesTargetAndSubscriptions()
    {
        var root = new Control { DataContext = new TestNumberViewModel(5) };
        var target = new TestBindingControl();
        root.AddChild(target);
        var binding = new Binding { Path = nameof(TestNumberViewModel.Value) };

        target.Value = (int) binding.ProvideValue(
            new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;
        Assert.That(target.Value, Is.EqualTo(5));

        var viewModel = (TestNumberViewModel) root.DataContext!;
        Assert.That(viewModel.SubscriptionAdds, Is.EqualTo(1));
        Assert.That(viewModel.SubscriptionRemoves, Is.Zero);

        viewModel.OtherValue = 8;
        Assert.That(viewModel.ValueReads, Is.EqualTo(1));
        Assert.That(target.Value, Is.EqualTo(5));

        viewModel.Value = 12;
        Assert.That(target.Value, Is.EqualTo(12));
        Assert.That(viewModel.SubscriptionAdds, Is.EqualTo(1));
        Assert.That(viewModel.SubscriptionRemoves, Is.Zero);

        // empty OnPropertyChanged event args should trigger a refresh of all properties
        viewModel.SetValueAndForceNotifyEmpty(14);
        Assert.That(target.Value, Is.EqualTo(14));

        var replacement = new TestNumberViewModel(27);
        root.DataContext = replacement;
        Assert.That(target.Value, Is.EqualTo(27));
        Assert.That(viewModel.SubscriptionRemoves, Is.EqualTo(1));
        Assert.That(replacement.SubscriptionAdds, Is.EqualTo(1));
    }

    [Test]
    public void Binding_NestedSourceReplaced_UpdatesTargetAndSubscriptions()
    {
        var oldChild = new TestNumberViewModel(5);
        var viewModel = new TestParentViewModel(oldChild);
        var root = new Control { DataContext = viewModel };
        var target = new TestBindingControl();
        root.AddChild(target);
        var binding = new Binding { Path = $"{nameof(TestParentViewModel.Child)}.{nameof(TestNumberViewModel.Value)}" };

        target.Value = (int) binding.ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;
        Assert.That(target.Value, Is.EqualTo(5));

        var newChild = new TestNumberViewModel(12);
        viewModel.Child = newChild;
        Assert.That(target.Value, Is.EqualTo(12));
        Assert.That(oldChild.SubscriptionRemoves, Is.EqualTo(1));
        Assert.That(newChild.SubscriptionAdds, Is.EqualTo(1));

        oldChild.Value = 20;
        Assert.That(target.Value, Is.EqualTo(12));

        newChild.Value = 27;
        Assert.That(target.Value, Is.EqualTo(27));
    }

    [Test]
    public void Binding_NestedSegmentChanges_RefreshesFromChangedSegment()
    {
        var oldChild = new TestNumberViewModel(5);
        var parent = new TestParentViewModel(oldChild);
        var root = new Control { DataContext = parent };
        var target = new TestBindingControl();
        root.AddChild(target);
        target.Value = (int) new Binding($"{nameof(TestParentViewModel.Child)}.{nameof(TestNumberViewModel.Value)}")
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;

        oldChild.Value = 6;
        Assert.That(target.Value, Is.EqualTo(6));
        Assert.That(parent.ChildReads, Is.EqualTo(1));

        var newChild = new TestNumberViewModel(12);
        parent.Child = newChild;
        Assert.That(parent.ChildReads, Is.EqualTo(2));
        Assert.That(oldChild.SubscriptionRemoves, Is.EqualTo(1));
        Assert.That(target.Value, Is.EqualTo(12));

        newChild.Value = 13;
        Assert.That(parent.ChildReads, Is.EqualTo(2));
        Assert.That(target.Value, Is.EqualTo(13));

        var replacement = new TestParentViewModel(new TestNumberViewModel(27));
        root.DataContext = replacement;
        Assert.That(replacement.ChildReads, Is.EqualTo(1));
        Assert.That(target.Value, Is.EqualTo(27));
        Assert.That(newChild.SubscriptionRemoves, Is.EqualTo(1));
    }

    [Test]
    public void Binding_SourceReplacedDuringNotification_IgnoresOldSource()
    {
        var oldChild = new TestNumberViewModel(5);
        var parent = new TestParentViewModel(oldChild);
        var replacement = new TestNumberViewModel(12);
        // oh god i really hope no one will do this in prod code
        oldChild.PropertyChanged += (_, _) => parent.Child = replacement;
        var root = new Control { DataContext = parent };
        var target = new TestBindingControl();
        root.AddChild(target);
        target.Value = (int) new Binding($"{nameof(TestParentViewModel.Child)}.{nameof(TestNumberViewModel.Value)}")
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;

        oldChild.Value = 99;
        Assert.That(target.Value, Is.EqualTo(12));
        // now no one will be able to blame me that this behaviour is not documented :clueless:
        replacement.Value = 27;
        Assert.That(target.Value, Is.EqualTo(27));
    }

    [Test]
    public void Binding_EarlierSegmentCannotNotify_RechecksEntirePath()
    {
        var oldChild = new TestNumberViewModel(5);
        var parent = CreateParent(oldChild);
        var root = new Control { DataContext = parent };
        var target = new TestBindingControl();
        root.AddChild(target);
        target.Value = (int) new Binding($"{nameof(TestParent<>.Child)}.{nameof(TestNumberViewModel.Value)}")
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;

        var replacement = new TestNumberViewModel(12);
        parent.Child = replacement;
        oldChild.Value = 99;
        Assert.That(target.Value, Is.EqualTo(12));
        replacement.Value = 27;
        Assert.That(target.Value, Is.EqualTo(27));
    }

    [Test]
    public void Binding_NestedSourceBecomesNullAndIsReplaced_TracksCurrentValue()
    {
        var oldChild = new TestViewModel("first");
        var parent = new NullableTextParentViewModel(oldChild);
        var root = new Control { DataContext = parent };
        var target = new TestWithElementNameControl();
        root.AddChild(target);
        target.Value = new Binding($"{nameof(NullableTextParentViewModel.Child)}.{nameof(TestViewModel.Text)}")
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestWithElementNameControl.Value)));

        oldChild.Text = "updated";
        Assert.That(target.Value, Is.EqualTo("updated"));
        parent.Child = null;
        Assert.That(target.Value, Is.Null);
        oldChild.Text = "stale";
        Assert.That(target.Value, Is.Null);

        var newChild = new TestViewModel("replacement");
        parent.Child = newChild;
        Assert.That(target.Value, Is.EqualTo("replacement"));
        newChild.Text = "new";
        Assert.That(target.Value, Is.EqualTo("new"));
    }

    [Test]
    public void Binding_TargetDisposed_StopsUpdatingAndUnsubscribes()
    {
        var viewModel = new TestNumberViewModel(5);
        var root = new Control { DataContext = viewModel };
        var target = new TestBindingControl();
        root.AddChild(target);
        var binding = new Binding { Path = nameof(TestNumberViewModel.Value) };

        target.Value = (int) binding.ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;
        ((IDisposable) target).Dispose();

        Assert.DoesNotThrow(() => viewModel.Value = 12);
        Assert.That(target.Value, Is.EqualTo(5));
        Assert.That(viewModel.SubscriptionRemoves, Is.EqualTo(1));
    }

    // TODO: Should we add logging for incompatible bindings and check the logs in this test?
    /*
    [Test]
    public void Binding_IncompatibleTargetPropertyType_RejectsValue()
    {
        var root = new Control { DataContext = new TestViewModel("text") };
        var target = new TestBindingControl();
        root.AddChild(target);
        var binding = new Binding { Path = nameof(TestViewModel.Text) };

        Assert.That(
            () => binding.ProvideValue(new TestServices(root, target, nameof(TestBindingControl.Value))),
            Throws.TypeOf<InvalidOperationException>());
    }
    */

    [Test]

    public void Binding_TargetIsDataContext_TracksParentContextAndProperty()
    {
        var nestedViewModel = new TestNumberViewModel(5);
        var viewModel = new TestParentViewModel(nestedViewModel);
        var root = new Control { DataContext = viewModel };
        var panel = new Control();
        var target = new TestBindingControl();
        panel.AddChild(target);

        var contextBinding = new Binding(nameof(TestParentViewModel.Child));
        panel.DataContext = contextBinding.ProvideValue(new StubServiceProvider(root, panel, nameof(Control.DataContext)));
        var valueBinding = new Binding(nameof(TestNumberViewModel.Value));
        target.Value = (int) valueBinding.ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;
        root.AddChild(panel);

        Assert.That(panel.DataContext, Is.SameAs(nestedViewModel));
        Assert.That(target.Value, Is.EqualTo(5));

        var replacement = new TestNumberViewModel(12);
        viewModel.Child = replacement;
        Assert.That(panel.DataContext, Is.SameAs(replacement));
        Assert.That(target.Value, Is.EqualTo(12));
        Assert.That(nestedViewModel.SubscriptionRemoves, Is.EqualTo(1));

        var otherRoot = new Control { DataContext = new TestParentViewModel(new TestNumberViewModel(27)) };
        root.RemoveChild(panel);
        otherRoot.AddChild(panel);
        Assert.That(target.Value, Is.EqualTo(27));

        viewModel.Child = new TestNumberViewModel(99);
        Assert.That(target.Value, Is.EqualTo(27));
    }

    [Test]
    public void Binding_ParentContextIsClearedOrReplaced_ClearsAndRestoresNestedContext()
    {
        var firstNestedViewModel = new TestNumberViewModel(5);
        var firstViewModel = new TestParentViewModel(firstNestedViewModel);
        var firstRoot = new Control { DataContext = firstViewModel };
        var panel = new Control();
        var target = new TestWithElementNameControl();
        firstRoot.AddChild(panel);
        panel.AddChild(target);

        panel.DataContext = new Binding(nameof(TestParentViewModel.Child))
            .ProvideValue(new StubServiceProvider(firstRoot, panel, nameof(Control.DataContext)));
        target.Value = new Binding()
            .ProvideValue(new StubServiceProvider(firstRoot, target, nameof(TestWithElementNameControl.Value)));
        Assert.That(panel.DataContext, Is.SameAs(firstNestedViewModel));
        Assert.That(target.Value, Is.SameAs(firstNestedViewModel));

        // cut controls from root, while only root have DataContext
        firstRoot.RemoveChild(panel);
        Assert.That(panel.DataContext, Is.Null);
        Assert.That(target.Value, Is.Null);
        firstViewModel.Child = new TestNumberViewModel(6);
        Assert.That(panel.DataContext, Is.Null);

        var secondNestedViewModel = new TestNumberViewModel(12);
        var secondViewModel = new TestParentViewModel(secondNestedViewModel);
        var secondRoot = new Control { DataContext = secondViewModel };
        secondRoot.AddChild(panel);
        Assert.That(panel.DataContext, Is.SameAs(secondNestedViewModel));
        Assert.That(target.Value, Is.SameAs(secondNestedViewModel));
        firstViewModel.Child = new TestNumberViewModel(7);
        Assert.That(panel.DataContext, Is.SameAs(secondNestedViewModel));

        secondRoot.DataContext = null;
        Assert.That(panel.DataContext, Is.Null);
        Assert.That(target.Value, Is.Null);
        secondViewModel.Child = new TestNumberViewModel(13);
        Assert.That(panel.DataContext, Is.Null);

        secondRoot.DataContext = secondViewModel;
        Assert.That(panel.DataContext, Is.SameAs(secondViewModel.Child));
        Assert.That(target.Value, Is.SameAs(secondViewModel.Child));
        secondRoot.ClearDataContext();
        Assert.That(panel.DataContext, Is.Null);
        Assert.That(target.Value, Is.Null);

        var finalChild = new TestNumberViewModel(27);
        secondRoot.DataContext = new TestParentViewModel(finalChild);
        Assert.That(panel.DataContext, Is.SameAs(finalChild));
        Assert.That(target.Value, Is.SameAs(finalChild));
    }

    [Test]
    public void Binding_TwentyNestedGetterNotifications_ResolvesValue()
    {
        // this fires changes on getter - cursed, but technically possible.
        // It is limited at 20 + original = 21, anything over that throws - to avoid stack overflow
        var source = new SelfNotifyingViewModel(42) { NotificationsRemaining = 20 };
        var root = new Control { DataContext = source };
        var target = new TestBindingControl();
        root.AddChild(target);

        target.Value = (int) new Binding(nameof(SelfNotifyingViewModel.Value))
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;

        Assert.That(source.Reads, Is.EqualTo(21));
        Assert.That(target.Value, Is.EqualTo(42));
    }

    [Test]
    public void Binding_ExcessiveNestedGetterNotifications_ThrowsAndRecovers()
    {
        var source = new SelfNotifyingViewModel(42);
        var root = new Control { DataContext = source };
        var target = new TestBindingControl();
        root.AddChild(target);
        target.Value = (int) new Binding(nameof(SelfNotifyingViewModel.Value))
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value)))!;

        source.NotificationsRemaining = 21;
        var initialReadsAfterBinding = source.Reads;
        Assert.That(
            () => source.RaiseChanged(),
            Throws.InstanceOf<InvalidOperationException>().With.Message.Contains("exceeded 20 nested resolutions")
        );
        Assert.That(source.Reads - initialReadsAfterBinding, Is.EqualTo(21));

        // still works after resetting
        source.NotificationsRemaining = 0;
        source.RaiseChanged();
        Assert.That(target.Value, Is.EqualTo(42));
    }

    [Test]
    public void Binding_ExcessiveNotificationsDuringInitialResolution_Throws()
    {
        var source = new SelfNotifyingViewModel(42) { NotificationsRemaining = 21 };
        var root = new Control { DataContext = source };
        var target = new TestBindingControl();
        root.AddChild(target);

        Assert.That(
            () => new Binding(nameof(SelfNotifyingViewModel.Value))
                .ProvideValue(new StubServiceProvider(root, target, nameof(TestBindingControl.Value))),
            Throws.InstanceOf<InvalidOperationException>().With.Message.Contains("exceeded 20 nested resolutions")
        );
        Assert.That(source.Reads, Is.EqualTo(21));
    }

    [Test]
    public void Binding_ExplicitNullDataContext_DoesNotUseRootCodeBehind()
    {
        var root = new TestRoot { Text = "root value" };
        var panel = new Control { DataContext = null };
        var label = new Label();
        panel.AddChild(label);
        root.AddChild(panel);

        label.Text = (string?) new Binding(nameof(TestRoot.Text))
            .ProvideValue(new StubServiceProvider(root, label, nameof(Label.Text)));
        Assert.That(label.Text, Is.Null.Or.Empty);

        panel.ClearDataContext();
        Assert.That(label.Text, Is.Null.Or.Empty);

        root.DataContext = new TestViewModel("context value");
        Assert.That(label.Text, Is.EqualTo("context value"));

        panel.DataContext = null;
        Assert.That(label.Text, Is.Null.Or.Empty);
    }

    [Test]
    public void Binding_EmptyPathWithElementName_ReturnsNamedControl()
    {
        var root = new Control();
        var source = new Control();
        var target = new TestWithElementNameControl();
        var scope = new NameScope();
        scope.Register("source", source);
        scope.Complete();

        var value = new Binding { ElementName = "source" }
            .ProvideValue(new StubServiceProvider(root, target, nameof(TestWithElementNameControl.Value), scope));
        Assert.That(value, Is.SameAs(source));
    }

    [Test]
    public void Binding_ElementNameMissing_ThrowsWhenNameScopeCompletes()
    {
        var root = new Control();
        var target = new TestWithElementNameControl();
        var scope = new NameScope();
        new Binding { ElementName = "missing" }.ProvideValue(
            new StubServiceProvider(root, target, nameof(TestWithElementNameControl.Value), scope));

        Assert.That(() => scope.Complete(), Throws.InvalidOperationException.With.Message.Contains("missing"));
    }

    [Test]
    public void CompiledXaml_InheritedAndNestedDataContexts_UpdateBoundControls()
    {
        var root = new BindingInheritanceTestControl();
        var outer = root.FindControl<Label>("OuterLabel");
        var inner = root.FindControl<Label>("InnerLabel");
        var nestedViewModel = new TestViewModel("inner");
        var viewModel = new TestTextParentViewModel("outer", nestedViewModel);

        root.DataContext = viewModel;
        Assert.That(outer.Text, Is.EqualTo("outer"));
        Assert.That(inner.Text, Is.EqualTo("inner"));

        var replacementNested = new TestViewModel("replacement");
        viewModel.Child = replacementNested;
        Assert.That(inner.Text, Is.EqualTo("replacement"));
        nestedViewModel.Text = "old";
        Assert.That(inner.Text, Is.EqualTo("replacement"));
        replacementNested.Text = "updated";
        Assert.That(inner.Text, Is.EqualTo("updated"));

        root.DataContext = new TestTextParentViewModel("new outer", new TestViewModel("new inner"));
        Assert.That(outer.Text, Is.EqualTo("new outer"));
        Assert.That(inner.Text, Is.EqualTo("new inner"));
    }

    [Test]
    public void CompiledXaml_InheritedReadonlyFieldInDataContext_TracksContextReplacement()
    {
        var root = new BindingInheritanceTestControl();
        var label = root.FindControl<Label>("FieldLabel");
        root.DataContext = new TestTextParentViewModel("first", new TestViewModel("child"));
        Assert.That(label.Text, Is.EqualTo("first"));
        root.DataContext = new TestTextParentViewModel("replacement", new TestViewModel("child"));
        Assert.That(label.Text, Is.EqualTo("replacement"));
    }

    [Test]
    public void CompiledXaml_NamedElementBindings_ResolveAndTrackChanges()
    {
        var root = new BindingInheritanceTestControl();
        var forward = root.FindControl<Label>("ForwardLabel");
        var backward = root.FindControl<Label>("BackwardLabel");
        var rootLabel = root.FindControl<Label>("RootLabel");
        var nestedLabel = root.FindControl<Label>("NestedLabel");
        var rootContextLabel = root.FindControl<Label>("RootContextLabel");

        Assert.That(forward.Text, Is.EqualTo("initial"));
        Assert.That(backward.Text, Is.EqualTo("initial"));
        Assert.That(rootLabel.Text, Is.EqualTo("root"));
        Assert.That(nestedLabel.Text, Is.EqualTo("nested"));

        root.DataContext = new TestTextParentViewModel("context", new TestViewModel("child"));
        Assert.That(rootContextLabel.Text, Is.EqualTo("context"));

        root.RootText = "updated root";
        Assert.That(rootLabel.Text, Is.EqualTo("updated root"));

        var previous = root.Nested;
        previous.Text = "changed nested";
        Assert.That(nestedLabel.Text, Is.EqualTo("changed nested"));
        root.Nested = new BindingNestedSource { Text = "replacement" };
        previous.Text = "old";
        Assert.That(nestedLabel.Text, Is.EqualTo("replacement"));
        root.Nested.Text = "updated nested";
        Assert.That(nestedLabel.Text, Is.EqualTo("updated nested"));

        // data-context change is not on-time pony.
        root.DataContext = new TestTextParentViewModel("new context", new TestViewModel("child"));
        Assert.That(rootContextLabel.Text, Is.EqualTo("new context"));
    }

    #region data models, stubs and controls for tests

    private sealed class StubServiceProvider(Control root, Control target, string targetProperty, NameScope? scope = null)
        : IServiceProvider, ITestRootObjectProvider, ITestProvideValueTarget, IXamlNameScopeProvider
    {
        public object RootObject => root;
        public object TargetObject => target;
        public object TargetProperty => targetProperty;
        public NameScope NameScope => scope ?? throw new InvalidOperationException("No name scope was supplied.");

        public object? GetService(Type serviceType)
        {
            return serviceType == typeof(ITestRootObjectProvider) || serviceType == typeof(ITestProvideValueTarget)
                ? this
                : null;
        }
    }

    private sealed class TestViewModel(string text) : NotifyOnPropertyChangedBase
    {
        public string Text
        {
            get;
            set
            {
                field = value;
                OnPropertyChanged();
            }
        } = text;
    }

    private sealed class TestFieldViewModel(int value)
    {
        public int Value = value;
    }

    private sealed class TestFieldParent<T>(T child)
    {
        public T Child = child;
    }

    private static TestFieldParent<TChild> CreateFieldParent<TChild>(TChild child) => new(child);

    private sealed class TestParent<T>(T child)
    {
        public T Child { get; set; } = child;

    }

    private static TestParent<TChild> CreateParent<TChild>(TChild child) => new(child);

    private sealed class TestNotifyingFieldViewModel(int value) : NotifyOnPropertyChangedBase
    {
        public int Value = value;

        public void SetValue(int value)
        {
            Value = value;
            OnPropertyChanged(nameof(Value));
        }
    }

    [Virtual]
    private class TestPropertyBase
    {
        public string Value => "property";
    }

    private sealed class TestFieldHidingProperty : TestPropertyBase
    {
        public new string Value = "field";
    }

    private sealed class TestRoot : Control
    {
        public string Text
        {
            get;
            set
            {
                field = value;
                OnPropertyChanged();
            }
        } = string.Empty;
    }

    private sealed class TestBindingControl : Control
    {
        public int Value
        {
            get;
            set
            {
                if (Disposed)
                    throw new ObjectDisposedException(nameof(TestBindingControl));

                field = value;
            }
        }

        public void RaisePropertyChanged(string propertyName)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private sealed class TestReimplementedNotifierControl : Control, INotifyPropertyChanged
    {
        event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged
        {
            add { }
            remove { }
        }

        public int Value { get; set; }
    }

    private sealed class TestWithElementNameControl : Control
    {
        public object? Value { get; set; }
    }

    private sealed class TestNumberViewModel(int value) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        private int _value = value;

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                _propertyChanged += value;
                SubscriptionAdds++;
            }
            remove
            {
                _propertyChanged -= value;
                SubscriptionRemoves++;
            }
        }

        public int SubscriptionAdds { get; private set; }
        public int SubscriptionRemoves { get; private set; }

        public int Value
        {
            get
            {
                ValueReads++;
                return _value;
            }
            set
            {
                _value = value;
                OnPropertyChanged();
            }
        }

        public int ValueReads { get; private set; }

        public int OtherValue
        {
            get;
            set
            {
                field = value;
                OnPropertyChanged();
            }
        }

        public void SetValueAndForceNotifyEmpty(int value)
        {
            _value = value;
            OnPropertyChanged(string.Empty);
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    private sealed class TestParentViewModel(TestNumberViewModel child) : NotifyOnPropertyChangedBase
    {
        public int ChildReads { get; private set; }

        public TestNumberViewModel Child
        {
            get
            {
                ChildReads++;
                return field;
            }
            set
            {
                field = value;
                OnPropertyChanged();
            }
        } = child;
    }

    private sealed class NullableTextParentViewModel(TestViewModel? child) : NotifyOnPropertyChangedBase
    {
        public TestViewModel? Child
        {
            get;
            set
            {
                field = value;
                OnPropertyChanged();
            }
        } = child;
    }

    private sealed class SelfNotifyingViewModel(int returnValue) : NotifyOnPropertyChangedBase
    {
        public int NotificationsRemaining { get; set; }
        public int Reads { get; private set; }

        public int Value
        {
            get
            {
                Reads++;
                if (NotificationsRemaining > 0)
                {
                    NotificationsRemaining--;
                    OnPropertyChanged();
                }

                return returnValue;
            }
        }

        public void RaiseChanged()
        {
            OnPropertyChanged(nameof(Value));
        }
    }

    private sealed class TestReentrantSetterControl : Control
    {
        private int _value;
        public Action? OnSet { get; set; }

        public int Value
        {
            get => _value;
            set
            {
                _value = value;
                OnSet?.Invoke();
            }
        }
    }

    [Virtual]
    private class TestTextParentFields(string text) : NotifyOnPropertyChangedBase
    {
        public readonly string FieldText = text;
    }

    private sealed class TestTextParentViewModel(string text, TestViewModel child) : TestTextParentFields(text)
    {
        public string Text { get; } = text;

        public TestViewModel Child
        {
            get;
            set
            {
                field = value;
                OnPropertyChanged();
            }
        } = child;
    }

    #endregion
}
