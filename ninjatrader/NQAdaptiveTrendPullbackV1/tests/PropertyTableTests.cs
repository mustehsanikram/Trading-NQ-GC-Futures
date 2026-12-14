using System;
using System.IO;
using System.Text.RegularExpressions;
using NinjaTrader.NinjaScript.NQSuite;
using Xunit;

namespace NQAdaptiveTrendPullbackV1.Tests
{
    /// <summary>
    /// The NinjaScript property defaults are generated from a table; these tests prove the generated
    /// defaults equal the Core defaults and that every Core parameter is exposed (no orphan or dead property).
    /// </summary>
    public class PropertyTableTests
    {
        private static string GeneratedSource()
        {
            return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "NQAdaptiveTrendPullbackV1.Properties.cs"));
        }

        private static string Body(string src, string method)
        {
            int i = src.IndexOf(method, StringComparison.Ordinal);
            Assert.True(i >= 0, method + " not found");
            int open = src.IndexOf('{', i);
            int close = src.IndexOf("        }", open, StringComparison.Ordinal);
            return src.Substring(open, close - open);
        }

        [Fact]
        public void GeneratedDefaultsMatchCoreDefaults()
        {
            string body = Body(GeneratedSource(), "private void ApplyPropertyDefaults()");
            StrategyConfiguration core = new StrategyConfiguration();
            int checkedCount = 0;
            foreach (Match m in Regex.Matches(body, @"(\w+) = (.+?);"))
            {
                string name = m.Groups[1].Value;
                string lit = m.Groups[2].Value;
                object expected = ExpectedFromCore(core, name);
                string text = expected is bool ? ((bool)expected ? "true" : "false")
                    : expected is double ? ((double)expected).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : expected is string ? "\"" + expected + "\""
                    : expected.ToString();
                Assert.True(text == lit, name + ": generated '" + lit + "' but core default is '" + text + "'");
                checkedCount++;
            }
            Assert.Equal(66, checkedCount);
        }

        [Fact]
        public void EveryCoreParameterIsExposedAsAProperty()
        {
            string src = GeneratedSource();
            foreach (var f in typeof(StrategyConfiguration).GetFields())
            {
                if (f.IsLiteral) continue; // constants
                if (f.Name == "BuyDays" || f.Name == "SellDays") continue; // exposed per weekday
                Assert.True(Regex.IsMatch(src, @"public \w+ " + f.Name + @" \{ get; set; \}"), f.Name + " has no NinjaScript property");
                Assert.Contains("cfg." + f.Name + " = " + f.Name + ";", src);
            }
            string[] days = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" };
            for (int i = 0; i < 5; i++)
            {
                Assert.Contains("cfg.BuyDays[" + i + "] = Buy" + days[i] + ";", src);
                Assert.Contains("cfg.SellDays[" + i + "] = Sell" + days[i] + ";", src);
            }
        }

        private static object ExpectedFromCore(StrategyConfiguration core, string name)
        {
            System.Reflection.FieldInfo f = typeof(StrategyConfiguration).GetField(name);
            if (f != null) return f.GetValue(core);
            Match m = Regex.Match(name, "^(Buy|Sell)(Monday|Tuesday|Wednesday|Thursday|Friday)$");
            Assert.True(m.Success, "unknown property " + name);
            int idx = Array.IndexOf(new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" }, m.Groups[2].Value);
            return (m.Groups[1].Value == "Buy" ? core.BuyDays : core.SellDays)[idx];
        }
    }
}
