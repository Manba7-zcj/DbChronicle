using System;
using System.Collections.Generic;

using DbChronicle.Common.Enums;
using DbChronicle.Diagnostics;
using DbChronicle.Models;

namespace DbChronicle.Compilation.Checks
{
    public static class SyntaxIssueCategory
    {
        public const string UnclosedQuote = "unclosed-quote";
        public const string UnbalancedParen = "unbalanced-paren";
        public const string UnsupportedFeature = "unsupported-feature";
        public const string UnknownFunction = "unknown-function";
        public const string UnknownRoutine = "unknown-routine";
        public const string UnknownAccessMethod = "unknown-access-method";
        public const string ReservedWord = "reserved-word";
        public const string StructuralSyntax = "structural-syntax";
        public const string DuplicateColumn = "duplicate-column";
        public const string UnknownColumn = "unknown-column";
        public const string AggregateNesting = "aggregate-nesting";
        public const string MissingClause = "missing-clause";
        public const string GroupingMisuse = "grouping-misuse";
        public const string DistinctOnMismatch = "distinct-on-mismatch";
    }

    internal interface ISyntaxIssueDetector
    {
        string Category { get; }

        void Detect(SyntaxIssueContext context);
    }

    internal sealed class SyntaxIssueContext
    {
        public string Dialect { get; set; }
        public string Version { get; set; }
        public IList<DdlToken> Statement { get; set; }
        public DialectDdlModel Model { get; set; }
        public string ChangeId { get; set; }
        public string Table { get; set; }
        public List<CompileDiagnostic> Sink { get; set; }

        public string HeadWord { get; set; }
        public bool IsSelect { get; set; }
        public bool IsInsert { get; set; }
        public bool IsMySqlFamily { get; set; }
        public bool IsPostgreSql { get; set; }
        public HashSet<string> Flags { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public DdlToken At(int index)
        {
            return index >= 0 && index < Statement.Count ? Statement[index] : null;
        }

        public bool MatchWord(int index, string word)
        {
            var token = At(index);
            return token != null && token.Is(word);
        }

        public bool IsSymbol(int index, string symbol)
        {
            var token = At(index);
            return token != null && token.Kind == DdlTokenKind.Symbol && token.Text == symbol;
        }

        public bool ContainsName(string word)
        {
            foreach (var token in Statement)
            {
                if (token.Is(word))
                {
                    return true;
                }
            }
            return false;
        }

        public bool ContainsSequence(string a, string b)
        {
            for (var i = 0; i + 1 < Statement.Count; i++)
            {
                if (Statement[i].Is(a) && Statement[i + 1].Is(b))
                {
                    return true;
                }
            }
            return false;
        }

        public bool ContainsSequence(string a, string b, string c)
        {
            for (var i = 0; i + 2 < Statement.Count; i++)
            {
                if (Statement[i].Is(a) && Statement[i + 1].Is(b) && Statement[i + 2].Is(c))
                {
                    return true;
                }
            }
            return false;
        }        public int FindMatchingParen(int openIndex)
        {
            var depth = 0;
            for (var i = openIndex; i < Statement.Count; i++)
            {
                var token = Statement[i];
                if (token.Kind != DdlTokenKind.Symbol)
                {
                    continue;
                }
                if (token.Text == "(")
                {
                    depth++;
                }
                else if (token.Text == ")")
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        public bool HasTopLevelComma(int start, int end)
        {
            var depth = 0;
            for (var i = start; i < end && i < Statement.Count; i++)
            {
                var token = Statement[i];
                if (token.Kind != DdlTokenKind.Symbol)
                {
                    continue;
                }
                if (token.Text == "(")
                {
                    depth++;
                }
                else if (token.Text == ")")
                {
                    depth--;
                }
                else if (token.Text == "," && depth == 0)
                {
                    return true;
                }
            }
            return false;
        }

        public bool VersionBelow(int major, int minor, int patch = 0)
        {
            int m;
            int n;
            int p;
            if (!TryParseVersion(Version, out m, out n, out p))
            {
                return false;
            }
            if (m != major)
            {
                return m < major;
            }
            if (n != minor)
            {
                return n < minor;
            }
            return p < patch;
        }

        public bool VersionAtLeast(int major, int minor, int patch = 0)
        {
            int m;
            int n;
            int p;
            if (!TryParseVersion(Version, out m, out n, out p))
            {
                return false;
            }
            if (m != major)
            {
                return m > major;
            }
            if (n != minor)
            {
                return n > minor;
            }
            return p >= patch;
        }

        private static bool TryParseVersion(string version, out int major, out int minor, out int patch)
        {
            major = 0;
            minor = 0;
            patch = 0;
            if (string.IsNullOrEmpty(version))
            {
                return false;
            }

            var parts = version.Trim().Split('.');
            if (parts.Length == 0 || parts.Length > 3)
            {
                return false;
            }

            if (!int.TryParse(parts[0], out major))
            {
                return false;
            }
            if (parts.Length > 1 && !int.TryParse(LeadingDigits(parts[1]), out minor))
            {
                return false;
            }
            if (parts.Length > 2 && !int.TryParse(LeadingDigits(parts[2]), out patch))
            {
                return false;
            }
            return true;
        }

        private static string LeadingDigits(string text)
        {
            var end = 0;
            while (end < text.Length && char.IsDigit(text[end]))
            {
                end++;
            }
            return text.Substring(0, end);
        }

        public void Warn(string category, string message)
        {
            Sink.Add(new CompileDiagnostic
            {
                Code = DiagnosticCodes.DialectSyntaxUnsupported,
                Severity = DiagnosticSeverity.Warning,
                ChangeId = ChangeId,
                Table = Table,
                Message = "Dialect syntax precheck [" + category + "]: " + message
            });
        }
    }

    internal static class SyntaxIssueRegistry
    {
        private static readonly List<ISyntaxIssueDetector> Detectors = new List<ISyntaxIssueDetector>
        {
            new UnsupportedFeatureDetector(),
            new UnknownFunctionDetector(),
            new UnknownRoutineDetector(),
            new UnknownAccessMethodDetector(),
            new ReservedWordDetector(),
            new StructuralSyntaxDetector(),
            new DuplicateColumnDetector(),
            new UnknownColumnDetector(),
            new AggregateNestingDetector(),
            new MissingClauseDetector(),
            new GroupingMisuseDetector(),
            new DistinctOnMismatchDetector()
        };

        public static void RunAll(SyntaxIssueContext context)
        {
            foreach (var detector in Detectors)
            {
                detector.Detect(context);
            }
        }
    }
}