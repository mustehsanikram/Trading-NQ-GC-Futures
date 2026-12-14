using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;

namespace NQAdaptiveTrendPullbackV1.Tests
{
    /// <summary>
    /// Guards the delivery files: the single-file bundle must contain every source exactly as tested, the .txt must be
    /// byte-identical to the .cs, and the checksums must match. If a test here fails after a source edit, run
    /// tools/Build-Delivery.ps1 and commit the regenerated src/ and delivery/ files.
    /// </summary>
    public class DeliveryBundleTests
    {
        private static readonly string Root = FindRoot();

        private static string FindRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir, "tools", "Build-Delivery.ps1"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("NQAdaptiveTrendPullbackV1 root not found from " + AppContext.BaseDirectory);
        }

        private static string Crlf(string s) { return s.Replace("\r\n", "\n").Replace("\n", "\r\n"); }

        private static string Normalize(string s) { return s.TrimStart('﻿').Replace("\r\n", "\n"); }

        // The body of a source file as the bundler keeps it: top-level using lines removed, trailing blanks trimmed.
        private static string Body(string path)
        {
            string[] lines = Normalize(File.ReadAllText(path)).Split('\n');
            List<string> kept = new List<string>();
            bool seenNamespace = false;
            foreach (string line in lines)
            {
                if (!seenNamespace && line.StartsWith("namespace ", StringComparison.Ordinal)) seenNamespace = true;
                if (!seenNamespace && line.StartsWith("using ", StringComparison.Ordinal)) continue;
                kept.Add(line.TrimEnd());
            }
            return string.Join("\n", kept).Trim('\n');
        }

        private static IEnumerable<string> SourceFiles()
        {
            string shared = Path.GetFullPath(Path.Combine(Root, "..", "Core"));
            yield return Path.Combine(shared, "PriceMath.cs");
            yield return Path.Combine(shared, "SessionVwapCalculator.cs");
            foreach (string f in Directory.GetFiles(Path.Combine(Root, "Core"), "*.cs")) yield return f;
            yield return Path.Combine(Root, "Adapter", "NQAdaptiveTrendPullbackV1.cs");
            yield return Path.Combine(Root, "Adapter", "NQAdaptiveTrendPullbackV1.Properties.cs");
        }

        [Fact]
        public void BundleContainsEverySourceExactlyAsTested()
        {
            string bundle = Normalize(File.ReadAllText(Path.Combine(Root, "src", "NQAdaptiveTrendPullbackV1.cs")));
            foreach (string source in SourceFiles())
            {
                string body = Body(source);
                Assert.True(body.Length > 0, source);
                Assert.True(bundle.Contains(body), "bundle is stale or missing " + Path.GetFileName(source) + "; run tools/Build-Delivery.ps1");
            }
        }

        [Fact]
        public void BundleIsAsciiWithCrlfAndEndsWithANewline()
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(Root, "src", "NQAdaptiveTrendPullbackV1.cs"));
            foreach (byte b in bytes) Assert.True(b < 0x80, "non-ASCII byte in bundle");
            string text = Encoding.ASCII.GetString(bytes);
            Assert.Equal(Crlf(text), text);
            Assert.EndsWith("\r\n", text);
        }

        [Fact]
        public void TxtIsByteIdenticalToCs()
        {
            byte[] cs = File.ReadAllBytes(Path.Combine(Root, "src", "NQAdaptiveTrendPullbackV1.cs"));
            byte[] txt = File.ReadAllBytes(Path.Combine(Root, "delivery", "NQAdaptiveTrendPullbackV1.txt"));
            Assert.Equal(cs, txt);
        }

        [Fact]
        public void ChecksumFileMatchesBothFiles()
        {
            byte[] cs = File.ReadAllBytes(Path.Combine(Root, "src", "NQAdaptiveTrendPullbackV1.cs"));
            string hash;
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(cs)).Replace("-", "").ToLowerInvariant();
            string sums = File.ReadAllText(Path.Combine(Root, "delivery", "SHA256SUMS.txt")).Replace("\r\n", "\n");
            Assert.Equal(hash + "  NQAdaptiveTrendPullbackV1.cs\n" + hash + "  NQAdaptiveTrendPullbackV1.txt\n", sums);
        }

        [Fact]
        public void BundleDeclaresTheStrategyOnceAndTheReleaseClass()
        {
            string bundle = File.ReadAllText(Path.Combine(Root, "src", "NQAdaptiveTrendPullbackV1.cs"));
            Assert.Contains("RELEASE CLASS: IMPLEMENTED_NOT_COMPILED", bundle);
            Assert.Equal(1, Count(bundle, "public partial class NQAdaptiveTrendPullbackV1 : Strategy"));
            // The class is partial: one namespace block for the logic, one for the generated properties.
            Assert.Equal(2, Count(bundle, "namespace NinjaTrader.NinjaScript.Strategies"));
            Assert.Equal(2, Count(bundle, "public partial class NQAdaptiveTrendPullbackV1"));
            // No production source may reach for anything that makes a trade other than the managed methods.
            Assert.DoesNotContain("SubmitOrderUnmanaged", bundle);
            Assert.DoesNotContain("IsUnmanaged = true", bundle);
        }

        private static int Count(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
