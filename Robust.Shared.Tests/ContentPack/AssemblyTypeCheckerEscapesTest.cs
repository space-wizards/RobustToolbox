using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Moq;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;

namespace Robust.Shared.Tests.ContentPack;

/// <summary>
/// Tests assemblies that the C# compiler would never emit, so they're built by hand.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[TestOf(typeof(AssemblyTypeChecker))]
internal sealed class AssemblyTypeCheckerEscapesTest
{
    private const string AccessorNamespace = "System.Runtime.CompilerServices";
    private const string AccessorName = "UnsafeAccessorAttribute";

    [Test]
    public void ValidAssemblyAllowed()
    {
        var asm = new TestAssembly();
        var outer = asm.AddType("Content.Test", "Outer");
        asm.AddType("", "Global");
        asm.AddField(outer, "Number", b => b.Int32());
        asm.Nest(asm.AddType("", "Nested"), outer);
        asm.Nest(asm.AddType("", "<Content.Test.IFoo.Bar>d__1"), outer);

        AssertAllowed(asm);
    }

    [Test]
    public void DottedTypeNameBlocked()
    {
        var asm = new TestAssembly();
        asm.AddType("", $"{AccessorNamespace}.{AccessorName}");

        AssertBlocked(asm, "Type names may not contain dots");
    }

    [Test]
    public void DottedNestedTypeNameBlocked()
    {
        var asm = new TestAssembly();
        var outer = asm.AddType("Content.Test", "Outer");
        asm.Nest(asm.AddType("", $"{AccessorNamespace}.{AccessorName}"), outer);

        AssertBlocked(asm, "Type names may not contain dots");
    }

    [Test]
    public void NestedTypeNamespaceBlocked()
    {
        var asm = new TestAssembly();
        var outer = asm.AddType("Content.Test", "Outer");
        asm.Nest(asm.AddType(AccessorNamespace, AccessorName), outer);

        AssertBlocked(asm, "Nested types may not have a namespace");
    }

    [Test]
    public void DottedTypeReferenceBlocked()
    {
        var asm = new TestAssembly();
        var parent = asm.AddTypeRef(asm.RobustShared, "Robust.Shared.GameObjects", "EntityUid");
        asm.AddTypeRef(parent, "", $"{AccessorNamespace}.{AccessorName}");

        AssertBlocked(asm, "Access to type not allowed");
    }

    [Test]
    public void RefFieldBlocked()
    {
        var asm = new TestAssembly();
        asm.AddField(asm.AddType("Content.Test", "Holder"), "Ref", b => b.Builder.WriteBytes(new byte[] { 0x10, 0x08 })); // int32&

        AssertBlocked(asm, "Ref fields are not allowed");
    }

    [Test]
    public void TypedReferenceFieldBlocked()
    {
        var asm = new TestAssembly();
        asm.AddField(asm.AddType("Content.Test", "Holder"), "Ref", b => b.Builder.WriteByte(0x16));

        AssertBlocked(asm, "Ref fields are not allowed");
    }

    [Test]
    public void GenericBaseTypeChecked()
    {
        var asm = new TestAssembly();
        var weakReference = asm.AddTypeRef(asm.Runtime, "System", "WeakReference`1");
        var signature = new BlobBuilder();
        new BlobEncoder(signature).TypeSpecificationSignature()
            .GenericInstantiation(weakReference, 1, false)
            .AddArgument()
            .String();

        asm.AddType("Content.Test", "Bad", asm.Metadata.AddTypeSpecification(asm.Metadata.GetOrAddBlob(signature)));

        AssertBlocked(asm, "Inheriting of type not allowed");
    }

    [Test]
    public void InterfaceOnContentBaseChecked()
    {
        var asm = new TestAssembly();
        var parent = asm.AddType("Content.Test", "Parent");
        var child = asm.AddType("Content.Test", "Child", parent);
        asm.Metadata.AddInterfaceImplementation(child, asm.AddTypeRef(asm.Runtime, "System", "Uri"));

        AssertBlocked(asm, "Implementing of interface not allowed");
    }

    [Test]
    [TestCase(ILOpCode.Ldsfld, true)]
    [TestCase(ILOpCode.Ldsflda, true)] // The C# compiler emits this for method calls.
    [TestCase(ILOpCode.Stsfld, false)]
    public void ExternalReadonlyStructField(ILOpCode opCode, bool allowed)
    {
        var asm = new TestAssembly();
        var entityUid = asm.AddTypeRef(asm.RobustShared, "Robust.Shared.GameObjects", nameof(EntityUid));
        var signature = new BlobBuilder();
        new BlobEncoder(signature).FieldSignature().Type(entityUid, true);
        asm.AddFieldAccess(entityUid, nameof(EntityUid.Invalid), signature, opCode);

        if (allowed)
            AssertAllowed(asm);
        else
            AssertBlocked(asm, "Writing to external readonly fields is not allowed");
    }

    [Test]
    public void ExternalRefFieldBlocked()
    {
        var asm = new TestAssembly();
        var signature = new BlobBuilder();
        signature.WriteBytes(new byte[] { 0x06, 0x10, 0x08 }); // int32&
        var entityUid = asm.AddTypeRef(asm.RobustShared, "Robust.Shared.GameObjects", nameof(EntityUid));
        asm.AddFieldAccess(entityUid, "Ref", signature, ILOpCode.Ldsfld);

        AssertBlocked(asm, "Access to ref field not allowed");
    }

    [Test]
    public void ReadOnlyRefReadAllowed()
    {
        var asm = new TestAssembly();
        asm.AddSpanAccess(code => code.OpCode(ILOpCode.Ldind_u2));

        AssertAllowed(asm);
    }

    [Test]
    public void ReadOnlyRefWriteBlocked()
    {
        var asm = new TestAssembly();
        asm.AddSpanAccess(code =>
        {
            code.OpCode(ILOpCode.Dup);
            code.LoadConstantI4('a');
            code.OpCode(ILOpCode.Stind_i2);
        });

        AssertBlocked(asm, "Writing to a readonly reference is not allowed");
    }

    [Test]
    public void ReadOnlyRefWriteThroughLocalBlocked()
    {
        var asm = new TestAssembly();
        asm.AddSpanAccess(code =>
        {
            code.StoreLocal(1);
            code.LoadLocal(1);
            code.LoadConstantI4('a');
            code.OpCode(ILOpCode.Stind_i2);
            code.LoadLocal(1);
        });

        AssertBlocked(asm, "Writing to a readonly reference is not allowed");
    }

    [Test]
    public void MissingReadOnlyModifierBlocked()
    {
        var asm = new TestAssembly();
        asm.AddSpanAccess(code => code.OpCode(ILOpCode.Ldind_u2), modifier: false);

        AssertBlocked(asm, "Unable to find method returning a reference");
    }

    [Test]
    [TestCase(ILOpCode.Conv_u)]
    [TestCase(ILOpCode.Conv_i)]
    [TestCase(ILOpCode.Conv_u8)]
    [TestCase(ILOpCode.Conv_i8)]
    [TestCase(ILOpCode.Conv_ovf_u)]
    [TestCase(ILOpCode.Conv_ovf_i_un)]
    public void ReadOnlyRefWriteThroughPointerBlocked(ILOpCode conversion)
    {
        var asm = new TestAssembly();
        asm.AddSpanAccess(code =>
        {
            code.OpCode(ILOpCode.Dup);
            code.OpCode(conversion);
            code.LoadConstantI4('a');
            code.OpCode(ILOpCode.Stind_i2);
        });

        AssertBlocked(asm, "Writing to a readonly reference is not allowed");
    }

    /// <summary>
    /// ILVerify doesn't look at the blocks following one with an error, including errors that we allow.
    /// </summary>
    [Test]
    public void AllowedVerifierErrorDoesNotHideOthers(
        [Values("InitOnly", "Constrained")] string error,
        [Values] bool conditional,
        [Values] bool valid)
    {
        var asm = new TestAssembly();
        asm.AddVerifierError(error, conditional, valid);

        if (valid)
            AssertAllowed(asm, verifyIL: true);
        else
            AssertBlocked(asm, "ILVerify: ", verifyIL: true);
    }

    private static void AssertAllowed(TestAssembly asm, bool verifyIL = false)
    {
        var (result, errors) = Check(asm, verifyIL);
        Assert.That(errors, Is.Empty);
        Assert.That(result, Is.True);
    }

    private static void AssertBlocked(TestAssembly asm, string message, bool verifyIL = false)
    {
        var (result, errors) = Check(asm, verifyIL);
        Assert.That(result, Is.False);
        Assert.That(errors, Has.Some.Contains(message));
    }

    private static (bool result, List<string> errors) Check(TestAssembly asm, bool verifyIL)
    {
        var errors = new List<string>();
        var sawmill = new Mock<ISawmill>();
        sawmill.Setup(s => s.Error(It.IsAny<string>())).Callback<string>(errors.Add);

        var checker = new AssemblyTypeChecker(sawmill.Object) { VerifyIL = verifyIL, DisableTypeCheck = false };
        using var stream = asm.Build();
        return (checker.CheckAssembly(stream), errors);
    }

    private sealed class TestAssembly
    {
        public readonly MetadataBuilder Metadata = new();
        public readonly AssemblyReferenceHandle Runtime;
        public readonly AssemblyReferenceHandle RobustShared;

        private readonly BlobBuilder _il = new();
        private readonly TypeReferenceHandle _object;
        private readonly List<(string Ns, string Name, EntityHandle Base, List<(string, BlobBuilder)> Fields)> _types = new();
        private readonly List<(TypeDefinitionHandle Nested, TypeDefinitionHandle Enclosing)> _nested = new();

        public TestAssembly()
        {
            Metadata.AddModule(0,
                Metadata.GetOrAddString("Content.Test.dll"),
                Metadata.GetOrAddGuid(Guid.NewGuid()),
                default,
                default);

            Metadata.AddAssembly(Metadata.GetOrAddString("Content.Test"),
                new Version(1, 0, 0, 0),
                default,
                default,
                0,
                AssemblyHashAlgorithm.None);

            Runtime = AddAssemblyRef("System.Runtime");
            RobustShared = AddAssemblyRef("Robust.Shared");
            _object = AddTypeRef(Runtime, "System", "Object");
        }

        private AssemblyReferenceHandle AddAssemblyRef(string name)
        {
            return Metadata.AddAssemblyReference(Metadata.GetOrAddString(name),
                new Version(1, 0, 0, 0),
                default,
                default,
                default,
                default);
        }

        public TypeReferenceHandle AddTypeRef(EntityHandle scope, string ns, string name)
        {
            return Metadata.AddTypeReference(scope, GetString(ns), Metadata.GetOrAddString(name));
        }

        public TypeDefinitionHandle AddType(string ns, string name, EntityHandle? baseType = null)
        {
            _types.Add((ns, name, baseType ?? _object, []));
            // Row 1 is <Module>.
            return MetadataTokens.TypeDefinitionHandle(_types.Count + 1);
        }

        public void Nest(TypeDefinitionHandle nested, TypeDefinitionHandle enclosing)
        {
            _nested.Add((nested, enclosing));
        }

        public void AddField(TypeDefinitionHandle type, string name, Action<SignatureTypeEncoder> encode)
        {
            var signature = new BlobBuilder();
            encode(new BlobEncoder(signature).FieldSignature());
            _types[MetadataTokens.GetRowNumber(type) - 2].Fields.Add((name, signature));
        }

        /// <summary>
        /// Add a method that accesses a static field on another type.
        /// </summary>
        public void AddFieldAccess(EntityHandle parent, string field, BlobBuilder signature, ILOpCode opCode)
        {
            // Must be the last type, so that it owns the method.
            AddType("Content.Test", "Accessor");

            var member = Metadata.AddMemberReference(parent,
                Metadata.GetOrAddString(field),
                Metadata.GetOrAddBlob(signature));

            var code = new InstructionEncoder(new BlobBuilder());
            var isStore = opCode == ILOpCode.Stsfld;
            code.OpCode(isStore ? ILOpCode.Ldsfld : opCode);
            code.Token(member);
            code.OpCode(isStore ? ILOpCode.Stsfld : ILOpCode.Pop);
            if (isStore)
                code.Token(member);
            code.OpCode(ILOpCode.Ret);

            var methodSignature = new BlobBuilder();
            new BlobEncoder(methodSignature).MethodSignature().Parameters(0, r => r.Void(), _ => { });

            Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static,
                MethodImplAttributes.IL,
                Metadata.GetOrAddString("Access"),
                Metadata.GetOrAddBlob(methodSignature),
                new MethodBodyStreamEncoder(_il).AddMethodBody(code),
                default);
        }

        /// <summary>
        /// Add a method that gets a reference to a character in a string, and does something with it.
        /// </summary>
        public void AddSpanAccess(Action<InstructionEncoder> encode, bool modifier = true)
        {
            // Must be the last type, so that it owns the method.
            AddType("Content.Test", "Accessor");

            var span = AddTypeRef(Runtime, "System", "ReadOnlySpan`1");
            var inAttribute = AddTypeRef(Runtime, "System.Runtime.InteropServices", "InAttribute");

            var spanSignature = new BlobBuilder();
            new BlobEncoder(spanSignature).TypeSpecificationSignature().GenericInstantiation(span, 1, true).AddArgument().Char();
            var charSpan = Metadata.AddTypeSpecification(Metadata.GetOrAddBlob(spanSignature));

            var convertSignature = new BlobBuilder();
            new BlobEncoder(convertSignature).MethodSignature().Parameters(1,
                r => r.Type().GenericInstantiation(span, 1, true).AddArgument().Char(),
                p => p.AddParameter().Type().String());
            var convert = Metadata.AddMemberReference(AddTypeRef(Runtime, "System", "String"),
                Metadata.GetOrAddString("op_Implicit"),
                Metadata.GetOrAddBlob(convertSignature));

            var getSignature = new BlobBuilder();
            new BlobEncoder(getSignature).MethodSignature(isInstanceMethod: true).Parameters(1,
                r =>
                {
                    if (modifier)
                        r.CustomModifiers().AddModifier(inAttribute, false);

                    r.Type(isByRef: true).GenericTypeParameter(0);
                },
                p => p.AddParameter().Type().Int32());
            var getItem = Metadata.AddMemberReference(charSpan,
                Metadata.GetOrAddString("get_Item"),
                Metadata.GetOrAddBlob(getSignature));

            var locals = new BlobBuilder();
            var localEncoder = new BlobEncoder(locals).LocalVariableSignature(2);
            localEncoder.AddVariable().Type().GenericInstantiation(span, 1, true).AddArgument().Char();
            localEncoder.AddVariable().Type(isByRef: true).Char();

            var code = new InstructionEncoder(new BlobBuilder());
            code.LoadString(Metadata.GetOrAddUserString("test"));
            code.Call(convert);
            code.StoreLocal(0);
            code.LoadLocalAddress(0);
            code.LoadConstantI4(0);
            code.OpCode(ILOpCode.Call);
            code.Token(getItem);
            encode(code);
            code.OpCode(ILOpCode.Pop);
            code.OpCode(ILOpCode.Ret);

            var methodSignature = new BlobBuilder();
            new BlobEncoder(methodSignature).MethodSignature().Parameters(0, r => r.Void(), _ => { });

            Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static,
                MethodImplAttributes.IL,
                Metadata.GetOrAddString("Access"),
                Metadata.GetOrAddBlob(methodSignature),
                new MethodBodyStreamEncoder(_il).AddMethodBody(code,
                    localVariablesSignature: Metadata.AddStandaloneSignature(Metadata.GetOrAddBlob(locals))),
                default);
        }

        /// <summary>
        /// Add a method that has an allowed ILVerify error in the first block, and possibly invalid code in a later one.
        /// </summary>
        public void AddVerifierError(string error, bool conditional, bool valid)
        {
            // Must be the last type, so that it owns the method.
            AddType("Content.Test", "Accessor");

            var entityUid = AddTypeRef(RobustShared, "Robust.Shared.GameObjects", nameof(EntityUid));
            var code = new InstructionEncoder(new BlobBuilder());

            switch (error)
            {
                case "InitOnly":
                    var fieldSignature = new BlobBuilder();
                    new BlobEncoder(fieldSignature).FieldSignature().Type(entityUid, true);
                    code.OpCode(ILOpCode.Ldsflda);
                    code.Token(Metadata.AddMemberReference(entityUid,
                        Metadata.GetOrAddString(nameof(EntityUid.Invalid)),
                        Metadata.GetOrAddBlob(fieldSignature)));
                    code.OpCode(ILOpCode.Pop);
                    break;

                case "Constrained":
                    var callSignature = new BlobBuilder();
                    new BlobEncoder(callSignature).MethodSignature().Parameters(1,
                        r => r.Type().Boolean(),
                        p => p.AddParameter().Type().String());
                    code.OpCode(ILOpCode.Ldnull);
                    code.OpCode(ILOpCode.Constrained);
                    code.Token(entityUid);
                    code.Call(Metadata.AddMemberReference(AddTypeRef(Runtime, "System", "String"),
                        Metadata.GetOrAddString("IsNullOrEmpty"),
                        Metadata.GetOrAddBlob(callSignature)));
                    code.OpCode(ILOpCode.Pop);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(error));
            }

            // Start a new block by branching to the next instruction.
            if (conditional)
                code.LoadConstantI4(0);

            code.OpCode(conditional ? ILOpCode.Brtrue_s : ILOpCode.Br_s);
            code.CodeBuilder.WriteByte(0);

            if (!valid)
            {
                // Read from an arbitrary address.
                code.LoadConstantI4(0);
                code.OpCode(ILOpCode.Conv_u);
                code.OpCode(ILOpCode.Ldind_u2);
                code.OpCode(ILOpCode.Pop);
            }

            code.OpCode(ILOpCode.Ret);

            var methodSignature = new BlobBuilder();
            new BlobEncoder(methodSignature).MethodSignature().Parameters(0, r => r.Void(), _ => { });

            Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static,
                MethodImplAttributes.IL,
                Metadata.GetOrAddString("Access"),
                Metadata.GetOrAddBlob(methodSignature),
                new MethodBodyStreamEncoder(_il).AddMethodBody(code),
                default);
        }

        public Stream Build()
        {
            var firstField = MetadataTokens.FieldDefinitionHandle(1);
            var firstMethod = MetadataTokens.MethodDefinitionHandle(1);

            Metadata.AddTypeDefinition(default, default, GetString("<Module>"), default, firstField, firstMethod);

            for (var i = 0; i < _types.Count; i++)
            {
                var (ns, name, baseType, fields) = _types[i];
                var nested = _nested.Any(n => MetadataTokens.GetRowNumber(n.Nested) == i + 2);
                var fieldStart = MetadataTokens.FieldDefinitionHandle(Metadata.GetRowCount(TableIndex.Field) + 1);

                foreach (var (fieldName, signature) in fields)
                {
                    Metadata.AddFieldDefinition(FieldAttributes.Public,
                        Metadata.GetOrAddString(fieldName),
                        Metadata.GetOrAddBlob(signature));
                }

                Metadata.AddTypeDefinition(
                    nested ? TypeAttributes.NestedPublic : TypeAttributes.Public,
                    GetString(ns),
                    Metadata.GetOrAddString(name),
                    baseType,
                    fieldStart,
                    firstMethod);
            }

            foreach (var (nested, enclosing) in _nested)
            {
                Metadata.AddNestedType(nested, enclosing);
            }

            var blob = new BlobBuilder();
            new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(Metadata), _il)
                .Serialize(blob);

            var stream = new MemoryStream();
            blob.WriteContentTo(stream);
            stream.Position = 0;
            return stream;
        }

        private StringHandle GetString(string value)
        {
            return value == "" ? default : Metadata.GetOrAddString(value);
        }
    }
}
