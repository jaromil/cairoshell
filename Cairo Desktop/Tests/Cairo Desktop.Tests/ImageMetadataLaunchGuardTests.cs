// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using CairoDesktop.Infrastructure.Services;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class ImageMetadataLaunchGuardTests
    {
        [Fact]
        public void GuardDetectsUnsafeProbeAndChecksProductionIncludingClosures()
        {
            var probe = typeof(ImageMetadataLaunchGuardTests).GetMethod(nameof(UnsafeProbe), BindingFlags.Static | BindingFlags.NonPublic);
            Assert.Contains(References(probe), Forbidden);
            var roots = new[] { typeof(FileMetadataLookup), typeof(WindowsImageMetadataSource), typeof(WindowsImagePathAccess), typeof(WindowIdentityLookup) };
            var methods = roots.SelectMany(Types).SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Cast<MethodBase>()
                .Concat(t.GetConstructors(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))).ToArray();
            Assert.True(methods.Length > 20);
            Assert.Contains(methods, m => m.DeclaringType.Name.Contains("DisplayClass", StringComparison.Ordinal));
            foreach (var method in methods)
            {
                Assert.DoesNotContain(References(method), Forbidden);
                var import = method.GetCustomAttribute<DllImportAttribute>();
                if (import == null) continue;
                Assert.Equal("kernel32.dll", import.Value);
                Assert.Contains(import.EntryPoint, new[] { "QueryDosDevice", "GetFinalPathNameByHandle", "CreateFile", "GetFileInformationByHandle" });
            }
        }

        // Never execute this fixture. Its IL is a positive control for the guard.
        private static void UnsafeProbe() => Process.Start("synthetic-CANARY-never-launched.exe");
        private static bool Forbidden(MethodBase method) =>
            method.DeclaringType == typeof(Process) || method.DeclaringType?.Namespace?.StartsWith("System.Net", StringComparison.Ordinal) == true ||
            method.Name.Contains("ShellExecute", StringComparison.OrdinalIgnoreCase) || method.Name.Contains("CreateProcess", StringComparison.OrdinalIgnoreCase) ||
            method.DeclaringType == typeof(MethodBase) && method.Name == "Invoke";

        private static IEnumerable<Type> Types(Type type)
        {
            yield return type;
            foreach (var child in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                foreach (var nested in Types(child)) yield return nested;
        }

        private static readonly Dictionary<ushort, OpCode> Opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(x => x.FieldType == typeof(OpCode)).Select(x => (OpCode)x.GetValue(null)).ToDictionary(x => unchecked((ushort)x.Value));
        private static IEnumerable<MethodBase> References(MethodBase method)
        {
            var bytes = method.GetMethodBody()?.GetILAsByteArray();
            if (bytes == null) yield break;
            for (int offset = 0; offset < bytes.Length;)
            {
                ushort key = bytes[offset++];
                if (key == 0xFE) key = (ushort)(0xFE00 | bytes[offset++]);
                var code = Opcodes[key];
                if (code.OperandType == OperandType.InlineMethod)
                    yield return method.Module.ResolveMethod(BitConverter.ToInt32(bytes, offset), method.DeclaringType?.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null);
                offset += code.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(bytes, offset),
                    _ => 4
                };
            }
        }
    }
}
