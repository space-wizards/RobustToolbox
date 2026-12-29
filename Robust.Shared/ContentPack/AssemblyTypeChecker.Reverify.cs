using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using ILVerify;
using Internal.IL;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace Robust.Shared.ContentPack
{
    internal sealed partial class AssemblyTypeChecker
    {
        // Store only the verification details needed by the sandbox checker.
        private sealed record VerifyError(
            string Message,
            MethodDefinitionHandle Method,
            TypeDefinitionHandle Type,
            ErrorArgument[]? ErrorArguments);

        /// <summary>
        /// Verifies methods without letting allowed errors hide other ones.
        /// </summary>
        /// <remarks>
        /// ILVerify does not verify the blocks following a block with an error, no matter which error it is.
        /// So if we ignore an error, the rest of the method may have never been looked at.
        /// There is no public API to avoid that, so this needs to use ILVerify's internals.
        /// If those ever change this throws, rather than letting assemblies through.
        /// </remarks>
        private static class MethodReverifier
        {
            private const BindingFlags Flags =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DoNotWrapExceptions;

            private static readonly Type Importer = GetType("Internal.IL.ILImporter");
            private static readonly Type AbortException = GetType("Internal.IL.VerificationException");

            private static readonly ConstructorInfo ImporterConstructor =
                Importer.GetConstructor(Flags, [typeof(MethodDesc), typeof(MethodIL)]) ?? throw Missing("ILImporter..ctor");

            private static readonly MethodInfo ImporterVerify =
                Importer.GetMethod("Verify", Flags, Type.EmptyTypes) ?? throw Missing("ILImporter.Verify");

            private static readonly PropertyInfo ImporterReport =
                Importer.GetProperty("ReportVerificationError", Flags) ?? throw Missing("ILImporter.ReportVerificationError");

            private static readonly FieldInfo ImporterBlock =
                Importer.GetField("_currentBasicBlock", Flags) ?? throw Missing("ILImporter._currentBasicBlock");

            private static readonly PropertyInfo BlockErrorCount =
                ImporterBlock.FieldType.GetProperty("ErrorCount", Flags) ?? throw Missing("BasicBlock.ErrorCount");

            private static readonly MethodInfo VerifierGetModule =
                typeof(Verifier).GetMethod("GetModule", Flags) ?? throw Missing("Verifier.GetModule");

            /// <summary>
            /// Verify a method, continuing after allowed errors as if they didn't happen.
            /// </summary>
            /// <returns>All errors that are not allowed.</returns>
            public static List<VerifyError> Verify(
                Verifier verifier,
                PEReader peReader,
                MethodDefinitionHandle handle,
                HashSet<VerifierError> allowed)
            {
                var results = new List<VerifyError>();

                try
                {
                    var module = (EcmaModule) VerifierGetModule.Invoke(verifier, Flags, null, [peReader], null)!;
                    var method = (EcmaMethod) module.GetMethod(handle);
                    var importer = ImporterConstructor.Invoke(Flags, null, [method, EcmaMethodIL.Create(method)], null);

                    ImporterReport.SetValue(importer, (Action<ErrorArgument[], VerifierError>) ((args, code) =>
                    {
                        if (!allowed.Contains(code))
                        {
                            results.Add(new VerifyError(code.ToString(), handle, default, args));
                            return;
                        }

                        // The error was already counted, and any count above zero stops verification after this block.
                        if (ImporterBlock.GetValue(importer) is { } block)
                            BlockErrorCount.SetValue(block, (int) BlockErrorCount.GetValue(block)! - 1);
                    }));

                    ImporterVerify.Invoke(importer, Flags, null, null, null);
                }
                catch (Exception e) when (!AbortException.IsInstanceOfType(e) || results.Count == 0)
                {
                    results.Add(new VerifyError(e.Message, handle, default, null));
                }
                catch (Exception)
                {
                    // Verification of the method was aborted, the reason for that was already reported.
                }

                return results;
            }

            private static Type GetType(string name)
            {
                return typeof(Verifier).Assembly.GetType(name) ?? throw Missing(name);
            }

            private static MissingMemberException Missing(string name)
            {
                return new MissingMemberException($"ILVerify internals changed, unable to find {name}");
            }
        }
    }
}
