// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using CairoDesktop.Common;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class AppNameResolutionTests
    {
        [Theory]
        [InlineData("--private")]
        [InlineData("-Embedding")]
        [InlineData("--user-data-dir")]
        [InlineData("(v2)")]
        [InlineData("(x64)")]
        [InlineData("Editor (v2 beta)")]
        [InlineData("Editor (v2) Preview")]
        [InlineData("Microsoft Office 16")]
        [InlineData("[v2]")]
        [InlineData("Editor [x64] Preview")]
        [InlineData("Editor(v2)")]
        public void UnsafeTokensAdvanceMetadataRejectAliasesAndValidateFallback(string unsafeText)
        {
            var resolver = new AppNameResolver(genericLabel: "Anwendung");
            Assert.Equal(new AppNameResult("Good", AppNameSource.FileDescription),
                resolver.Resolve(new AppNameInput(ProductName: unsafeText, FileDescription: "Good")));
            Assert.Equal(new AppNameResult("Good", AppNameSource.ProductName),
                resolver.Resolve(new AppNameInput("Example!App", PackagedName: unsafeText, ProductName: "Good")));
            Assert.Equal(new AppNameResult("Anwendung", AppNameSource.Generic),
                resolver.Resolve(new AppNameInput(ProductName: unsafeText, FileDescription: unsafeText)));
            Assert.Equal(new AppNameResult("Application", AppNameSource.Generic),
                new AppNameResolver(genericLabel: unsafeText).Resolve(new AppNameInput()));
            Assert.Contains("executables[0]", Assert.Throws<ArgumentException>(() => new AppNameAliases(executables:
                new Dictionary<string, string> { ["Code.exe"] = unsafeText })).Message);
            Assert.Contains("aumids[0]", Assert.Throws<ArgumentException>(() => new AppNameAliases(aumids:
                new Dictionary<string, string> { ["Example!App"] = unsafeText })).Message);
        }

        [Theory]
        [InlineData("7-Zip")]
        [InlineData("1Password")]
        [InlineData("x64dbg")]
        [InlineData("v2rayN")]
        [InlineData("Version Control")]
        [InlineData("Vision2")]
        [InlineData("Editor Preview")]
        public void TokenBoundariesPreserveBrandWordsAndMeaningfulDigits(string brand)
        {
            Assert.Equal(new AppNameResult(brand, AppNameSource.ProductName),
                new AppNameResolver().Resolve(new AppNameInput(ProductName: brand)));
            var resolver = new AppNameResolver(new AppNameAliases(executables:
                new Dictionary<string, string> { ["Example.exe"] = brand }));
            Assert.Equal(new AppNameResult(brand, AppNameSource.UserExecutableAlias),
                resolver.Resolve(new AppNameInput(ExecutableLeaf: "Example.exe")));
            Assert.Equal(new AppNameResult(brand, AppNameSource.Generic),
                new AppNameResolver(genericLabel: brand).Resolve(new AppNameInput()));
        }

        [Theory]
        [InlineData(0, AppNameSource.UserAumidAlias, "User exact")]
        [InlineData(1, AppNameSource.UserExecutableAlias, "User leaf")]
        [InlineData(2, AppNameSource.ShippedAumidAlias, "Shipped exact")]
        [InlineData(3, AppNameSource.ShippedExecutableAlias, "Shipped leaf")]
        [InlineData(4, AppNameSource.PackagedName, "Packaged")]
        [InlineData(5, AppNameSource.ProductName, "Product")]
        [InlineData(6, AppNameSource.FileDescription, "Description")]
        [InlineData(7, AppNameSource.ExecutableStem, "Fallback")]
        [InlineData(8, AppNameSource.Generic, "Anwendung")]
        public void AdjacentCandidatesFollowCompletePriorityOrder(int removed, AppNameSource source, string label)
        {
            var user = new AppNameAliases(
                removed < 1 ? new Dictionary<string, string> { ["Example!App"] = "User exact" } : null,
                removed < 2 ? new Dictionary<string, string> { ["Fallback.exe"] = "User leaf" } : null);
            var shipped = new AppNameAliases(
                removed < 3 ? new Dictionary<string, string> { ["Example!App"] = "Shipped exact" } : null,
                removed < 4 ? new Dictionary<string, string> { ["Fallback.exe"] = "Shipped leaf" } : null);
            var input = new AppNameInput("Example!App", removed < 8 ? "Fallback.exe" : null,
                removed < 5 ? "Packaged" : null, removed < 6 ? "Product" : null, removed < 7 ? "Description" : null);
            Assert.Equal(new AppNameResult(label, source), new AppNameResolver(user, shipped, "Anwendung").Resolve(input));
        }

        [Fact]
        public void DeletingOverrideRestoresShippedValueWithoutMutatingPriorSnapshot()
        {
            var aliases = new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" });
            var original = new AppNameResolver(aliases);
            Assert.Equal("Editor", original.Resolve(new AppNameInput(ExecutableLeaf: "Code.exe")).Label);
            Assert.Equal("Code", new AppNameResolver(AppNameAliases.Empty).Resolve(new AppNameInput(ExecutableLeaf: "Code.exe")).Label);
            Assert.Equal("Editor", original.Resolve(new AppNameInput(ExecutableLeaf: "Code.exe")).Label);
        }

        [Theory]
        [InlineData("ApplicationFrameHost.exe")]
        [InlineData("RUNDLL32.EXE")]
        [InlineData("dllhost.exe")]
        [InlineData("RuntimeBroker.exe")]
        [InlineData("dotnet.exe")]
        [InlineData("javaw.exe")]
        [InlineData("msedgewebview2.exe")]
        public void SharedHostNeverSuppliesChildExecutableAliasOrFileMetadata(string host)
        {
            var aliases = new AppNameAliases(executables: new Dictionary<string, string> { [host] = "Host hint" });
            var resolver = new AppNameResolver(aliases);
            var input = new AppNameInput("Example!Unmapped", host, ProductName: "Host product", FileDescription: "Host description");
            Assert.Equal(new AppNameResult("Application", AppNameSource.Generic), resolver.Resolve(input));
            Assert.Equal(new AppNameResult("Packaged child", AppNameSource.PackagedName),
                resolver.Resolve(input with { PackagedName = "Packaged child" }));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("ms-resource:AppName")]
        [InlineData("Budget-private-2026.xlsx")]
        [InlineData("v2.4.1")]
        [InlineData("Microsoft Office")]
        [InlineData("\udc00")]
        public void UnsafeGenericFallbackUsesValidatedBuiltInApplication(string generic)
        {
            Assert.Equal(new AppNameResult("Application", AppNameSource.Generic),
                new AppNameResolver(genericLabel: generic).Resolve(new AppNameInput()));
        }

        [Fact]
        public void LimitsCountTextElementsAndNeverCutCombiningOrSurrogateSequences()
        {
            var resolver = new AppNameResolver();
            string atLimit = string.Concat(Enumerable.Repeat("q\u0301", AppNameText.MaximumTextElements));
            Assert.Equal(atLimit, resolver.Resolve(new AppNameInput(ProductName: atLimit)).Label);
            Assert.Equal("Description", resolver.Resolve(new AppNameInput(ProductName: atLimit + "a", FileDescription: "Description")).Label);
            Assert.Equal("Description", resolver.Resolve(new AppNameInput(ProductName: new string('a', 1025), FileDescription: "Description")).Label);
            Assert.Equal("Editor 👩‍💻", resolver.Resolve(new AppNameInput(ProductName: "Editor 👩‍💻")).Label);
        }

        [Fact]
        public void DuplicateCanonicalKeysAndMalformedUserIdentityHaveIndexedDiagnostics()
        {
            var duplicate = new Dictionary<string, string> { ["Cafe\u0301.exe"] = "First", ["Café.exe"] = "Second" };
            Assert.Contains("executables[1]", Assert.Throws<ArgumentException>(() => new AppNameAliases(executables: duplicate)).Message);
            var malformed = new Dictionary<string, string> { ["Example\u202e!App"] = "App label" };
            Assert.Contains("aumids[0]", Assert.Throws<ArgumentException>(() => new AppNameAliases(aumids: malformed)).Message);
        }

        [Fact]
        public void RawIdentityIsNeverInterpretedOrEmittedAsMetadata()
        {
            var resolver = new AppNameResolver();
            var input = new AppNameInput("OpaqueIdentity", PackagedName: "OpaqueIdentity", ProductName: "OpaqueIdentity", FileDescription: "OpaqueIdentity");
            Assert.Equal(new AppNameResult("Application", AppNameSource.Generic), resolver.Resolve(input));
            Assert.Equal("Application", resolver.Resolve(new AppNameInput("Example!SecretChild")).Label);
            Assert.Equal("Product", resolver.Resolve(new AppNameInput("malformed\nidentity", PackagedName: "Packaged", ProductName: "Product")).Label);
        }

        [Fact]
        public void InputDiagnosticsDoNotPrintUntrustedMetadataOrLookupKeys()
        {
            var input = new AppNameInput("Example!SecretChild", "Secret.exe", "tab-CANARY", "Budget-private-2026.xlsx", "C:\\Private\\Docs\\");
            Assert.Equal("AppNameInput", input.ToString());
        }

        [Theory]
        [InlineData("7-Zip", "7-Zip")]
        [InlineData("1Password", "1Password")]
        [InlineData("应用程序", "应用程序")]
        [InlineData("محرر", "محرر")]
        [InlineData("Cafe\u0301\u00a0  Editor", "Café Editor")]
        [InlineData("Editor v2.4.1 x64", "Editor")]
        [InlineData("Editor-2.4.1", "Editor")]
        [InlineData("Editor (x64)", "Editor")]
        [InlineData("Foxtrot64", "Foxtrot64")]
        [InlineData("Editor x64 v2", "Editor")]
        [InlineData("Editor v2 x64", "Editor")]
        [InlineData("Editor version 17.4.2", "Editor")]
        [InlineData("Editor (v2.4.1)", "Editor")]
        [InlineData("𐐀𐐨", "𐐀𐐨")]
        public void SafeMetadataPreservesBrandsAndNormalizesSuffixes(string product, string expected)
        {
            Assert.Equal(new AppNameResult(expected, AppNameSource.ProductName),
                new AppNameResolver().Resolve(new AppNameInput(ProductName: product)));
        }

        [Theory]
        [InlineData("C:\\Private\\Docs\\")]
        [InlineData("https://example.invalid/private")]
        [InlineData("ms-resource:AppName")]
        [InlineData("@Example.dll,-123")]
        [InlineData("Budget-private-2026.xlsx")]
        [InlineData("Budget-private-2026.xlsm")]
        [InlineData("Budget-private-2026.xlsx)")]
        [InlineData("filename.pdf-v2.4.1")]
        [InlineData("version 17.4.2")]
        [InlineData("Editor v2 beta")]
        [InlineData("Editor v2beta")]
        [InlineData("Editor x64 beta")]
        [InlineData("Microsoft® Windows® Operating System")]
        [InlineData("Editor & private")]
        [InlineData("Editor $(private)")]
        [InlineData("%Private%")]
        [InlineData("\u200d\u200c")]
        [InlineData("\u0301\u0302")]
        [InlineData("\u2009\u00a0")]
        [InlineData("tab-CANARY --private")]
        [InlineData("Editor\u202eabc")]
        [InlineData("Editor\nCanary")]
        [InlineData("17.4.2")]
        [InlineData("v2.4.1")]
        [InlineData("x64")]
        [InlineData("Microsoft Office")]
        [InlineData("Application Frame Host")]
        [InlineData("Unknown")]
        [InlineData("Editor17.4.2")]
        public void UnsafeRuntimeMetadataAdvancesToDescription(string unsafeProduct)
        {
            Assert.Equal(new AppNameResult("Safe Editor", AppNameSource.FileDescription),
                new AppNameResolver().Resolve(new AppNameInput(ProductName: unsafeProduct, FileDescription: "Safe Editor")));
        }

        [Fact]
        public void ActualMalformedSurrogatesFailClosedInRuntimeAliasesAndFallback()
        {
            foreach (string malformed in new[] { new string('\ud800', 1), new string('\udc00', 1), "Editor" + new string('\ud800', 1) })
            {
                Assert.Equal("Safe Editor", new AppNameResolver().Resolve(new AppNameInput(ProductName: malformed, FileDescription: "Safe Editor")).Label);
                Assert.Equal("Application", new AppNameResolver(genericLabel: malformed).Resolve(new AppNameInput()).Label);
                Assert.Contains("executables[0]", Assert.Throws<ArgumentException>(() => new AppNameAliases(executables:
                    new Dictionary<string, string> { ["Code.exe"] = malformed })).Message);
            }
        }

        [Theory]
        [InlineData("C:\\Private\\Docs\\")]
        [InlineData("Budget-private-2026.xlsx")]
        [InlineData("17.4.2")]
        [InlineData("Editor\u2066Canary")]
        public void UnsafeUserAliasesAreRejectedWithLocation(string unsafeLabel)
        {
            var error = Assert.Throws<ArgumentException>(() => new AppNameAliases(executables:
                new Dictionary<string, string> { ["Code.exe"] = unsafeLabel }));
            Assert.Contains("executables[0]", error.Message);
            Assert.DoesNotContain(unsafeLabel, error.Message);
        }

        [Fact]
        public void PackagedMetadataRequiresExactIdentityAndBeatsFileMetadata()
        {
            var resolver = new AppNameResolver();
            var input = new AppNameInput("Example!Draw", PackagedName: "Draw", ProductName: "Product");
            Assert.Equal(new AppNameResult("Draw", AppNameSource.PackagedName), resolver.Resolve(input));
            Assert.Equal(new AppNameResult("Product", AppNameSource.ProductName), resolver.Resolve(input with { ExactAumid = null }));
        }

        [Fact]
        public void ExecutableStemRemovesOnlyFinalExtension()
        {
            Assert.Equal(new AppNameResult("Example.Editor", AppNameSource.ExecutableStem),
                new AppNameResolver().Resolve(new AppNameInput(ExecutableLeaf: "Example.Editor.exe")));
            Assert.Equal(new AppNameResult("Editor", AppNameSource.ExecutableStem),
                new AppNameResolver().Resolve(new AppNameInput(ExecutableLeaf: "Editor-v2.4.1.exe")));
        }

        [Theory]
        [InlineData("ExPlOrEr.ExE", "Explorer")]
        [InlineData("cOdE.eXe", "Code")]
        [InlineData("FiReFoX.ExE", "Firefox")]
        [InlineData("ChRoMe.ExE", "Chrome")]
        [InlineData("MsEdGe.ExE", "Edge")]
        [InlineData("wInDoWsTeRmInAl.ExE", "Terminal")]
        [InlineData("wInWoRd.ExE", "Word")]
        [InlineData("eXcEl.ExE", "Excel")]
        [InlineData("pOwErPnT.ExE", "PowerPoint")]
        public void ShippedPairsUseOrdinalCaseInsensitiveLeaves(string executable, string expected)
        {
            var result = new AppNameResolver().Resolve(new AppNameInput(ExecutableLeaf: executable));
            Assert.Equal(new AppNameResult(expected, AppNameSource.ShippedExecutableAlias), result);
            Assert.Equal(9, AppNameResolver.ShippedAliases.Executables.Count);
        }

        [Fact]
        public void TwoExactAumidsUnderOneHostResolveSeparately()
        {
            var resolver = new AppNameResolver(new AppNameAliases(aumids: new Dictionary<string, string>
            {
                ["Example.Suite_abc123!Draw"] = "Draw",
                ["Example.Suite_abc123!Write"] = "Write"
            }));
            var first = new AppNameInput("Example.Suite_abc123!Draw", "ApplicationFrameHost.exe");
            var second = first with { ExactAumid = "Example.Suite_abc123!Write" };
            Assert.Equal(new AppNameResult("Draw", AppNameSource.UserAumidAlias), resolver.Resolve(first));
            Assert.Equal(new AppNameResult("Write", AppNameSource.UserAumidAlias), resolver.Resolve(second));
            Assert.NotEqual(first, second);
            Assert.Equal(AppNameSource.Generic, resolver.Resolve(first with { ExactAumid = "example.suite_abc123!Draw" }).Source);
        }

        [Fact]
        public void EqualDisplayNamesDoNotMergeDifferentExecutableInputs()
        {
            var resolver = new AppNameResolver(new AppNameAliases(executables: new Dictionary<string, string>
            {
                ["first.exe"] = "Editor", ["second.exe"] = "Editor"
            }));
            var first = new AppNameInput(ExecutableLeaf: "first.exe");
            var second = new AppNameInput(ExecutableLeaf: "second.exe");
            Assert.Equal(resolver.Resolve(first), resolver.Resolve(second));
            Assert.NotEqual(first, second);
        }

        [Fact]
        public void ExactAumidAliasWinsOverExecutableHint()
        {
            var resolver = new AppNameResolver(new AppNameAliases(
                new Dictionary<string, string> { ["Example!App"] = "Exact" },
                new Dictionary<string, string> { ["Code.exe"] = "Hint" }));
            Assert.Equal(new AppNameResult("Exact", AppNameSource.UserAumidAlias),
                resolver.Resolve(new AppNameInput("Example!App", "CODE.EXE")));
            Assert.Equal(new AppNameResult("Hint", AppNameSource.UserExecutableAlias),
                resolver.Resolve(new AppNameInput(ExecutableLeaf: "CODE.EXE")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("C:\\Private\\Code.exe")]
        [InlineData("/private/Code.exe")]
        [InlineData("Code")]
        [InlineData("Code.exe --private")]
        [InlineData("Code\n.exe")]
        public void AbsentOrNonLeafIdentityNeverMatchesExecutableAlias(string executable)
        {
            Assert.Equal(new AppNameResult("Application", AppNameSource.Generic),
                new AppNameResolver().Resolve(new AppNameInput(ExecutableLeaf: executable)));
        }

        [Fact]
        public void NamingContractContainsOnlyMetadataAndKeys()
        {
            Assert.Equal(new[] { "ExactAumid", "ExecutableLeaf", "FileDescription", "PackagedName", "ProductName" },
                typeof(AppNameInput).GetProperties().Select(p => p.Name).OrderBy(n => n).ToArray());
            Assert.All(typeof(AppNameInput).GetProperties(), p => Assert.Equal(typeof(string), p.PropertyType));
            Assert.Throws<ArgumentNullException>(() => new AppNameResolver().Resolve(null));
        }

        [Fact]
        public void AliasSnapshotsCannotBeChangedByCallerOrConsumer()
        {
            var entries = new Dictionary<string, string> { ["Code.exe"] = "Editor" };
            var aliases = new AppNameAliases(executables: entries);
            entries["Code.exe"] = "Changed";
            Assert.Equal("Editor", aliases.Executables["CODE.EXE"]);
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)aliases.Executables).Add("other.exe", "Other"));
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)AppNameResolver.ShippedAliases.Executables).Clear());
        }

        [Fact]
        public void InvalidAliasKeysAndDuplicateLeavesReportEntryLocation()
        {
            var duplicate = new[] { new KeyValuePair<string, string>("Code.exe", "Code"), new KeyValuePair<string, string>("CODE.EXE", "Other") };
            Assert.Contains("executables[1]", Assert.Throws<ArgumentException>(() => new AppNameAliases(executables: duplicate)).Message);
            var path = new Dictionary<string, string> { ["C:\\Private\\Code.exe"] = "Code" };
            Assert.Contains("executables[0]", Assert.Throws<ArgumentException>(() => new AppNameAliases(executables: path)).Message);
            Assert.Contains("aumids[0]", Assert.Throws<ArgumentException>(() => new AppNameAliases(aumids:
                new Dictionary<string, string> { [""] = "App" })).Message);
        }
    }
}
