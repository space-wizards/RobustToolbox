using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using ILVerify;

namespace Robust.Shared.ContentPack
{
    internal sealed partial class AssemblyTypeChecker
    {
        // Indexed by opcode, only used for how much an instruction pushes and pops.
        private static readonly FrozenDictionary<ILOpCode, OpCode> OpCodeInfo = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode) f.GetValue(null)!)
            .ToFrozenDictionary(o => (ILOpCode) (ushort) o.Value);

        /// <summary>
        /// Find writes through readonly references, such as "in" parameters and "ref readonly" returns.
        /// </summary>
        /// <remarks>
        /// ILVerify treats these like any other reference. This assumes that the IL is otherwise verifiable.
        /// </remarks>
        private static void CheckReadOnlyRefs(
            PEReader peReader,
            MetadataReader reader,
            List<(MemberReferenceHandle handle, MMemberRef parsed)> members,
            IResolver resolver,
            ConcurrentBag<SandboxError> errors)
        {
            var context = new ReadOnlyRefContext(reader, members, resolver, errors);

            Parallel.ForEach(reader.MethodDefinitions, handle =>
            {
                var method = reader.GetMethodDefinition(handle);
                if (method.RelativeVirtualAddress == 0)
                    return;

                string? error;
                try
                {
                    var body = peReader.GetMethodBody(method.RelativeVirtualAddress);
                    error = new ReadOnlyRefAnalysis(context, context.GetMethod(handle)!, body).Run();
                }
                catch (Exception e) when (e is InvalidDataException or BadImageFormatException
                                              or IndexOutOfRangeException or ArgumentException
                                              or InvalidOperationException or KeyNotFoundException
                                              or NotImplementedException or UnsupportedMetadataException)
                {
                    error = $"Unable to check readonly references ({e.Message})";
                }

                if (error != null)
                    errors.Add(new SandboxError($"{error} in {FormatMethodName(reader, method)}"));
            });
        }

        private static bool IsReadOnlyByRef(MType type)
        {
            return type is MTypeModified
                   {
                       Required: true,
                       ModifierType: MTypeReferenced { Name: "InAttribute" } or MTypeDefined { Name: "InAttribute" }
                   }
                   && IsByRef(type);
        }

        private static bool IsVoid(MType type)
        {
            return type switch
            {
                MTypePrimitive primitive => primitive.TypeCode == PrimitiveTypeCode.Void,
                // Init only setters.
                MTypeModified modified => IsVoid(modified.UnmodifiedType),
                _ => false
            };
        }

        private static bool HasReadOnlyAttribute(MetadataReader reader, CustomAttributeHandleCollection attributes)
        {
            foreach (var handle in attributes)
            {
                var constructor = reader.GetCustomAttribute(handle).Constructor;
                StringHandle name;

                if (constructor.Kind == HandleKind.MethodDefinition)
                {
                    var type = reader.GetMethodDefinition((MethodDefinitionHandle) constructor).GetDeclaringType();
                    name = reader.GetTypeDefinition(type).Name;
                }
                else
                {
                    var parent = reader.GetMemberReference((MemberReferenceHandle) constructor).Parent;
                    if (parent.Kind != HandleKind.TypeReference)
                        continue;

                    name = reader.GetTypeReference((TypeReferenceHandle) parent).Name;
                }

                if (reader.StringComparer.Equals(name, "IsReadOnlyAttribute")
                    || reader.StringComparer.Equals(name, "RequiresLocationAttribute"))
                {
                    return true;
                }
            }

            return false;
        }

        private sealed class ReadOnlyRefMethod
        {
            public required string Name;
            public required bool HasThis;
            public required ImmutableArray<bool> ByRefParameters;
            public required ImmutableArray<bool> ReadOnlyParameters;
            public required bool ReturnsVoid;
            public required bool ReturnsByRef;
            public required bool ReturnsReadOnly;

            /// <summary>
            /// Whether this can be called on a readonly reference without modifying it.
            /// </summary>
            public required bool ReadOnlyThis;
        }

        private sealed class ReadOnlyRefContext
        {
            private readonly MetadataReader _reader;
            private readonly TypeDefResolver _resolver;
            private readonly Dictionary<EntityHandle, MMemberRef> _members;
            private readonly HashSet<EntityHandle> _initOnly = new();
            private readonly ConcurrentDictionary<EntityHandle, ReadOnlyRefMethod?> _methods = new();
            private readonly ConcurrentDictionary<EntityHandle, ReadOnlyRefMethod?> _delegates = new();

            public ReadOnlyRefContext(
                MetadataReader reader,
                List<(MemberReferenceHandle handle, MMemberRef parsed)> members,
                IResolver resolver,
                ConcurrentBag<SandboxError> errors)
            {
                _reader = reader;
                _resolver = new TypeDefResolver(resolver);
                _members = members.ToDictionary(m => (EntityHandle) m.handle, m => m.parsed);

                foreach (var (handle, member) in members)
                {
                    switch (member)
                    {
                        case MMemberRefField field when IsByRef(field.FieldType):
                            errors.Add(new SandboxError($"Access to ref field not allowed: {field}"));
                            break;
                        case MMemberRefField field when IsExternalInitOnly(_resolver, field, out _):
                            _initOnly.Add(handle);
                            break;
                        // The whitelist ignores modifiers, so make sure content can't leave them out.
                        case MMemberRefMethod { ParentType: not MTypeWackyArray } method
                            when IsByRef(method.ReturnType) && !TryFindDefinition(handle, method, out _, out _):
                            errors.Add(new SandboxError($"Unable to find method returning a reference: {method}"));
                            break;
                    }
                }
            }

            public bool IsInitOnly(EntityHandle field)
            {
                return _initOnly.Contains(field);
            }

            public ReadOnlyRefMethod? GetMethod(EntityHandle handle)
            {
                if (handle.Kind == HandleKind.MethodSpecification)
                    handle = _reader.GetMethodSpecification((MethodSpecificationHandle) handle).Method;

                return _methods.GetOrAdd(handle, LoadMethod);
            }

            /// <summary>
            /// Get the Invoke() method of the delegate that is created by a constructor.
            /// </summary>
            public ReadOnlyRefMethod? GetDelegateInvoke(EntityHandle constructor)
            {
                return _delegates.GetOrAdd(constructor, LoadDelegateInvoke);
            }

            private ReadOnlyRefMethod? LoadMethod(EntityHandle handle)
            {
                if (handle.Kind == HandleKind.MethodDefinition)
                    return FromDefinition(_reader, (MethodDefinitionHandle) handle);

                if (!_members.TryGetValue(handle, out var member) || member is not MMemberRefMethod method)
                    return null;

                if (TryFindDefinition(handle, method, out var reader, out var definition))
                    return FromDefinition(reader, definition);

                // Array methods, or something that the other checks already reject.
                var modifiers = method.ParameterTypes.Select(IsReadOnlyByRef).ToImmutableArray();
                return new ReadOnlyRefMethod
                {
                    Name = method.ToString(),
                    HasThis = method.Header.IsInstance,
                    ByRefParameters = method.ParameterTypes.Select(IsByRef).ToImmutableArray(),
                    ReadOnlyParameters = modifiers,
                    ReturnsVoid = IsVoid(method.ReturnType),
                    ReturnsByRef = IsByRef(method.ReturnType),
                    ReturnsReadOnly = IsReadOnlyByRef(method.ReturnType),
                    ReadOnlyThis = false
                };
            }

            private ReadOnlyRefMethod? LoadDelegateInvoke(EntityHandle constructor)
            {
                MetadataReader reader;
                TypeDefinitionHandle type;

                if (constructor.Kind == HandleKind.MethodDefinition)
                {
                    reader = _reader;
                    type = reader.GetMethodDefinition((MethodDefinitionHandle) constructor).GetDeclaringType();
                }
                else if (!_members.TryGetValue(constructor, out var member)
                         || !TryFindType(constructor, member, out reader, out type))
                {
                    return null;
                }

                foreach (var handle in reader.GetTypeDefinition(type).GetMethods())
                {
                    if (reader.StringComparer.Equals(reader.GetMethodDefinition(handle).Name, "Invoke"))
                        return FromDefinition(reader, handle);
                }

                return null;
            }

            private bool TryFindDefinition(
                EntityHandle handle,
                MMemberRefMethod method,
                out MetadataReader reader,
                out MethodDefinitionHandle definition)
            {
                definition = default;
                return TryFindType(handle, method, out reader, out var type)
                       && TryFindDeclaredMethod(reader, type, method, out definition);
            }

            private bool TryFindType(
                EntityHandle handle,
                MMemberRef member,
                out MetadataReader reader,
                out TypeDefinitionHandle type)
            {
                reader = _reader;
                var parent = _reader.GetMemberReference((MemberReferenceHandle) handle).Parent;
                if (TryGetContentTypeDef(_reader, parent, out type))
                    return true;

                var parentType = member.ParentType is MTypeGeneric generic ? generic.GenericType : member.ParentType;
                return parentType is MTypeReferenced referenced && _resolver.TryResolve(referenced, out reader, out type);
            }

            private ReadOnlyRefMethod FromDefinition(MetadataReader reader, MethodDefinitionHandle handle)
            {
                var method = reader.GetMethodDefinition(handle);
                var signature = method.DecodeSignature(new TypeProvider(), 0);
                var byRef = signature.ParameterTypes.Select(IsByRef).ToImmutableArray();
                var readOnly = signature.ParameterTypes.Select(IsReadOnlyByRef).ToArray();

                // Virtual methods need the modifier: an override doesn't have to repeat the attribute.
                if ((method.Attributes & MethodAttributes.Virtual) == 0)
                {
                    foreach (var parameterHandle in method.GetParameters())
                    {
                        var parameter = reader.GetParameter(parameterHandle);
                        var index = parameter.SequenceNumber - 1;
                        if (index >= 0 && index < byRef.Length && byRef[index])
                            readOnly[index] |= HasReadOnlyAttribute(reader, parameter.GetCustomAttributes());
                    }
                }

                var type = reader.GetTypeDefinition(method.GetDeclaringType());
                var name = reader.GetString(method.Name);

                return new ReadOnlyRefMethod
                {
                    Name = $"{GetTypeFromDefinition(reader, method.GetDeclaringType())}.{name}",
                    HasThis = signature.Header.IsInstance,
                    ByRefParameters = byRef,
                    ReadOnlyParameters = readOnly.ToImmutableArray(),
                    ReturnsVoid = IsVoid(signature.ReturnType),
                    ReturnsByRef = IsByRef(signature.ReturnType),
                    ReturnsReadOnly = IsReadOnlyByRef(signature.ReturnType),
                    // Content can do what it wants with its own structs.
                    ReadOnlyThis = reader == _reader
                                   || name != ".ctor"
                                   && (IsObjectType(reader, type)
                                       || HasReadOnlyAttribute(reader, method.GetCustomAttributes())
                                       || HasReadOnlyAttribute(reader, type.GetCustomAttributes()))
                };
            }

            private static bool IsObjectType(MetadataReader reader, TypeDefinition type)
            {
                return reader.StringComparer.Equals(type.Namespace, "System")
                       && (reader.StringComparer.Equals(type.Name, "Object")
                           || reader.StringComparer.Equals(type.Name, "ValueType")
                           || reader.StringComparer.Equals(type.Name, "Enum"));
            }
        }

        /// <summary>
        /// Tracks which arguments, locals and stack slots of a method can contain a readonly reference.
        /// </summary>
        private sealed class ReadOnlyRefAnalysis
        {
            private readonly ReadOnlyRefContext _context;
            private readonly ReadOnlyRefMethod _method;
            private readonly MethodBodyBlock _body;

            private readonly List<(int Offset, int Next, ILInstruction Instruction)> _instructions = new();
            private readonly Dictionary<int, int> _indices = new();
            private readonly int _argCount;
            private readonly int _varCount;

            // Arguments and locals, followed by the stack.
            private readonly Dictionary<int, (bool[] Slots, int Depth)> _states = new();
            private readonly Stack<int> _pending = new();

            // Exception handlers can observe the variables at any point,
            // so in methods with those a variable is always considered readonly if it ever is.
            private readonly bool[]? _sharedVars;
            private bool _sharedVarsChanged;

            private bool[] _slots = [];
            private int _depth;
            private string? _error;

            public ReadOnlyRefAnalysis(ReadOnlyRefContext context, ReadOnlyRefMethod method, MethodBodyBlock body)
            {
                _context = context;
                _method = method;
                _body = body;
                _argCount = method.ByRefParameters.Length + (method.HasThis ? 1 : 0);
                _varCount = _argCount;

                var ilReader = new ILReader(body.GetILBytes()!);
                var offset = 0;
                while (ilReader.MoveNext(out var instruction))
                {
                    _indices.Add(offset, _instructions.Count);
                    _instructions.Add((offset, ilReader.Position, instruction));
                    offset = ilReader.Position;

                    // Rather than decoding the signature.
                    if (TryGetLocal(instruction, out var local))
                        _varCount = Math.Max(_varCount, _argCount + local + 1);
                }

                if (body.ExceptionRegions.Length != 0)
                    _sharedVars = new bool[_varCount];
            }

            public string? Run()
            {
                if (!CheckInstructions())
                    return _error;

                do
                {
                    _sharedVarsChanged = false;
                    _states.Clear();
                    _slots = new bool[_varCount + _body.MaxStack];
                    _depth = 0;

                    var firstArg = _method.HasThis ? 1 : 0;
                    for (var i = 0; i < _method.ReadOnlyParameters.Length; i++)
                    {
                        SetVar(firstArg + i, _method.ReadOnlyParameters[i]);
                    }

                    MergeInto(0);

                    foreach (var region in _body.ExceptionRegions)
                    {
                        _depth = 0;
                        if (region.Kind is ExceptionRegionKind.Catch or ExceptionRegionKind.Filter)
                            Push(false);

                        MergeInto(region.HandlerOffset);
                        if (region.Kind == ExceptionRegionKind.Filter)
                            MergeInto(region.FilterOffset);
                    }

                    while (_error == null && _pending.TryPop(out var offset))
                    {
                        RunBlock(offset);
                    }
                } while (_error == null && _sharedVarsChanged);

                return _error;
            }

            /// <summary>
            /// Does the checks that don't depend on control flow, and returns whether the rest needs to be checked.
            /// </summary>
            private bool CheckInstructions()
            {
                var hasReadOnly = _method.ReadOnlyParameters.Contains(true);

                for (var i = 0; i < _instructions.Count; i++)
                {
                    var instruction = _instructions[i].Instruction;
                    switch (instruction.OpCode)
                    {
                        case ILOpCode.Calli:
                        case ILOpCode.Jmp:
                            _error = $"Instruction not allowed: {instruction.OpCode}";
                            return false;

                        case ILOpCode.Call:
                        case ILOpCode.Callvirt:
                            hasReadOnly |= GetMethod(instruction).ReturnsReadOnly;
                            break;

                        case ILOpCode.Ldflda:
                        case ILOpCode.Ldsflda:
                            hasReadOnly |= _context.IsInitOnly(GetHandle(instruction));
                            break;

                        case ILOpCode.Ldftn:
                        case ILOpCode.Ldvirtftn:
                            if (i + 1 < _instructions.Count && _instructions[i + 1].Instruction is { OpCode: ILOpCode.Newobj } create)
                                CheckDelegate(GetMethod(instruction), _context.GetDelegateInvoke(GetHandle(create)));
                            else
                                _error = "Function pointers are not allowed";

                            if (_error != null)
                                return false;

                            break;
                    }
                }

                return hasReadOnly;
            }

            private void CheckDelegate(ReadOnlyRefMethod target, ReadOnlyRefMethod? invoke)
            {
                if (invoke == null)
                {
                    _error = "Unable to find delegate type";
                    return;
                }

                // Delegates can be bound to the first argument of a static method.
                var bound = target.ByRefParameters.Length - invoke.ByRefParameters.Length;
                var valid = !target.ReturnsReadOnly || invoke.ReturnsReadOnly;

                for (var i = 0; i < invoke.ByRefParameters.Length; i++)
                {
                    if (invoke.ReadOnlyParameters[i])
                        valid &= bound >= 0 && target.ReadOnlyParameters[bound + i];
                }

                if (!valid)
                    _error = $"Delegate to {target.Name} makes a readonly reference writable";
            }

            private void RunBlock(int offset)
            {
                var state = _states[offset];
                state.Slots.CopyTo(_slots, 0);
                _depth = state.Depth;

                for (var i = _indices[offset]; i < _instructions.Count; i++)
                {
                    var (_, next, instruction) = _instructions[i];
                    RunInstruction(instruction);

                    if (_error != null)
                        return;

                    if (instruction.OpCode == ILOpCode.Switch)
                    {
                        foreach (var target in instruction.SwitchTargets!)
                        {
                            MergeInto(next + target);
                        }
                    }
                    else if (instruction.OpCode.IsBranch())
                    {
                        // The reader doesn't sign extend these.
                        var target = instruction.OpCode.GetBranchOperandSize() == 1
                            ? (sbyte) instruction.Argument
                            : (int) instruction.Argument;

                        if (instruction.OpCode is ILOpCode.Leave or ILOpCode.Leave_s)
                            _depth = 0;

                        MergeInto(next + target);
                    }

                    if (OpCodeInfo[instruction.OpCode].FlowControl is FlowControl.Branch or FlowControl.Return or FlowControl.Throw)
                        return;

                    // Always merge, so that it doesn't matter which instructions are jumped to.
                    if (_states.ContainsKey(next) || instruction.OpCode.IsBranch() || instruction.OpCode == ILOpCode.Switch)
                    {
                        MergeInto(next);
                        return;
                    }
                }
            }

            private void RunInstruction(ILInstruction instruction)
            {
                var opCode = instruction.OpCode;

                if (TryGetLocal(instruction, out var local))
                {
                    RunVariable(opCode, _argCount + local, opCode is ILOpCode.Ldloca or ILOpCode.Ldloca_s, IsStoreLocal(opCode));
                    return;
                }

                if (TryGetArgument(instruction, out var arg))
                {
                    RunVariable(opCode,
                        arg,
                        opCode is ILOpCode.Ldarga or ILOpCode.Ldarga_s,
                        opCode is ILOpCode.Starg or ILOpCode.Starg_s);
                    return;
                }

                switch (opCode)
                {
                    case ILOpCode.Dup:
                        var value = Pop();
                        Push(value);
                        Push(value);
                        return;

                    case ILOpCode.Ldflda:
                        Push(Pop() | _context.IsInitOnly(GetHandle(instruction)));
                        return;

                    case ILOpCode.Ldsflda:
                        Push(_context.IsInitOnly(GetHandle(instruction)));
                        return;

                    case ILOpCode.Add:
                    case ILOpCode.Add_ovf:
                    case ILOpCode.Add_ovf_un:
                    case ILOpCode.Sub:
                    case ILOpCode.Sub_ovf:
                    case ILOpCode.Sub_ovf_un:
                        Push(Pop() | Pop());
                        return;

                    // Converting a reference to a pointer doesn't make it writable.
                    case ILOpCode.Conv_i:
                    case ILOpCode.Conv_u:
                    case ILOpCode.Conv_i8:
                    case ILOpCode.Conv_u8:
                    case ILOpCode.Conv_ovf_i:
                    case ILOpCode.Conv_ovf_u:
                    case ILOpCode.Conv_ovf_i8:
                    case ILOpCode.Conv_ovf_u8:
                    case ILOpCode.Conv_ovf_i_un:
                    case ILOpCode.Conv_ovf_u_un:
                    case ILOpCode.Conv_ovf_i8_un:
                    case ILOpCode.Conv_ovf_u8_un:
                        Push(Pop());
                        return;

                    case ILOpCode.Stfld:
                    case ILOpCode.Stobj:
                    case ILOpCode.Cpobj:
                    case ILOpCode.Stind_i:
                    case ILOpCode.Stind_i1:
                    case ILOpCode.Stind_i2:
                    case ILOpCode.Stind_i4:
                    case ILOpCode.Stind_i8:
                    case ILOpCode.Stind_r4:
                    case ILOpCode.Stind_r8:
                    case ILOpCode.Stind_ref:
                        Pop();
                        CheckWrite(Pop());
                        return;

                    case ILOpCode.Cpblk:
                    case ILOpCode.Initblk:
                        Pop();
                        Pop();
                        CheckWrite(Pop());
                        return;

                    case ILOpCode.Initobj:
                        CheckWrite(Pop());
                        return;

                    case ILOpCode.Call:
                    case ILOpCode.Callvirt:
                    case ILOpCode.Newobj:
                        RunCall(opCode, GetMethod(instruction));
                        return;

                    case ILOpCode.Ret:
                        if (!_method.ReturnsVoid && Pop() && _method.ReturnsByRef && !_method.ReturnsReadOnly)
                            _error = "Returning a readonly reference as writable is not allowed";
                        return;
                }

                var info = OpCodeInfo[opCode];
                var pop = GetStackCount(info.StackBehaviourPop);
                var push = GetStackCount(info.StackBehaviourPush);

                for (var i = 0; i < pop; i++)
                {
                    Pop();
                }

                for (var i = 0; i < push; i++)
                {
                    Push(false);
                }
            }

            private void RunVariable(ILOpCode opCode, int index, bool isAddress, bool isStore)
            {
                if (isStore)
                    SetVar(index, Pop());
                else if (isAddress)
                    Push(false);
                else
                    Push(_sharedVars?[index] ?? _slots[index]);
            }

            private void RunCall(ILOpCode opCode, ReadOnlyRefMethod method)
            {
                for (var i = method.ByRefParameters.Length - 1; i >= 0; i--)
                {
                    if (Pop() && method.ByRefParameters[i] && !method.ReadOnlyParameters[i])
                        _error = $"Passing a readonly reference as writable to {method.Name} is not allowed";
                }

                if (opCode == ILOpCode.Newobj)
                {
                    Push(false);
                    return;
                }

                if (method.HasThis && Pop() && !method.ReadOnlyThis)
                    _error = $"Calling {method.Name} on a readonly reference is not allowed";

                if (!method.ReturnsVoid)
                    Push(method.ReturnsReadOnly);
            }

            private void CheckWrite(bool isReadOnly)
            {
                if (isReadOnly)
                    _error = "Writing to a readonly reference is not allowed";
            }

            private void SetVar(int index, bool value)
            {
                _slots[index] = value;

                if (_sharedVars != null && value && !_sharedVars[index])
                {
                    _sharedVars[index] = true;
                    _sharedVarsChanged = true;
                }
            }

            private void Push(bool value)
            {
                _slots[_varCount + _depth++] = value;
            }

            private bool Pop()
            {
                if (_depth == 0)
                    throw new InvalidDataException("Stack underflow");

                return _slots[_varCount + --_depth];
            }

            private void MergeInto(int offset)
            {
                if (!_indices.ContainsKey(offset))
                    throw new InvalidDataException("Invalid branch target");

                if (!_states.TryGetValue(offset, out var state))
                {
                    _states.Add(offset, (_slots.ToArray(), _depth));
                    _pending.Push(offset);
                    return;
                }

                if (state.Depth != _depth)
                    throw new InvalidDataException("Stack depth mismatch");

                var changed = false;
                for (var i = 0; i < _varCount + _depth; i++)
                {
                    if (!_slots[i] || state.Slots[i])
                        continue;

                    state.Slots[i] = true;
                    changed = true;
                }

                if (changed)
                    _pending.Push(offset);
            }

            private ReadOnlyRefMethod GetMethod(ILInstruction instruction)
            {
                return _context.GetMethod(GetHandle(instruction)) ?? throw new InvalidDataException("Unknown method");
            }

            private static EntityHandle GetHandle(ILInstruction instruction)
            {
                return MetadataTokens.EntityHandle((int) instruction.Argument);
            }

            private static bool IsStoreLocal(ILOpCode opCode)
            {
                return opCode is ILOpCode.Stloc or ILOpCode.Stloc_s or >= ILOpCode.Stloc_0 and <= ILOpCode.Stloc_3;
            }

            private static bool TryGetLocal(ILInstruction instruction, out int index)
            {
                switch (instruction.OpCode)
                {
                    case >= ILOpCode.Ldloc_0 and <= ILOpCode.Ldloc_3:
                        index = instruction.OpCode - ILOpCode.Ldloc_0;
                        return true;
                    case >= ILOpCode.Stloc_0 and <= ILOpCode.Stloc_3:
                        index = instruction.OpCode - ILOpCode.Stloc_0;
                        return true;
                    case ILOpCode.Ldloc or ILOpCode.Ldloca or ILOpCode.Stloc
                        or ILOpCode.Ldloc_s or ILOpCode.Ldloca_s or ILOpCode.Stloc_s:
                        index = (ushort) instruction.Argument;
                        return true;
                    default:
                        index = 0;
                        return false;
                }
            }

            private static bool TryGetArgument(ILInstruction instruction, out int index)
            {
                switch (instruction.OpCode)
                {
                    case >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3:
                        index = instruction.OpCode - ILOpCode.Ldarg_0;
                        return true;
                    case ILOpCode.Ldarg or ILOpCode.Ldarga or ILOpCode.Starg
                        or ILOpCode.Ldarg_s or ILOpCode.Ldarga_s or ILOpCode.Starg_s:
                        index = (ushort) instruction.Argument;
                        return true;
                    default:
                        index = 0;
                        return false;
                }
            }

            private static int GetStackCount(StackBehaviour behaviour)
            {
                return behaviour switch
                {
                    StackBehaviour.Pop0 or StackBehaviour.Push0 => 0,
                    StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
                    StackBehaviour.Push1 or StackBehaviour.Pushi or StackBehaviour.Pushi8 or StackBehaviour.Pushr4
                        or StackBehaviour.Pushr8 or StackBehaviour.Pushref => 1,
                    StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi
                        or StackBehaviour.Popi_popi8 or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8
                        or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi or StackBehaviour.Push1_push1 => 2,
                    StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8
                        or StackBehaviour.Popref_popi_popr4 or StackBehaviour.Popref_popi_popr8
                        or StackBehaviour.Popref_popi_popref or StackBehaviour.Popref_popi_pop1 => 3,
                    _ => throw new InvalidDataException($"Unknown stack behaviour: {behaviour}")
                };
            }
        }
    }
}
