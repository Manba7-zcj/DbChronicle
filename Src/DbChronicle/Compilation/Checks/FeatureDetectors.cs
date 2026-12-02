using System;
using System.Collections.Generic;

namespace DbChronicle.Compilation.Checks
{
    internal sealed class UnsupportedFeatureDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.UnsupportedFeature; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            var version = context.Version;
            var headWord = context.HeadWord;

            if (context.IsMySqlFamily && string.Equals(headWord, "WITH", StringComparison.OrdinalIgnoreCase)
                && context.VersionBelow(8, 0))
            {
                context.Warn(Category, "MySQL 5.7 does not support CTE (WITH clause requires 8.0+)");
            }
            if (context.IsPostgreSql && context.IsInsert && context.MatchWord(1, "IGNORE"))
            {
                context.Warn(Category, "PostgreSQL does not support INSERT IGNORE (use ON CONFLICT DO NOTHING)");
            }
            if (context.IsMySqlFamily && context.ContainsName("RETURNING"))
            {
                context.Warn(Category, "MySQL does not support the RETURNING clause");
            }
            if (context.IsMySqlFamily && context.ContainsName("MATCH_RECOGNIZE"))
            {
                context.Warn(Category, "MySQL does not support MATCH_RECOGNIZE");
            }
            if (context.IsPostgreSql && string.Equals(headWord, "REPLACE", StringComparison.OrdinalIgnoreCase)
                && context.MatchWord(1, "INTO"))
            {
                context.Warn(Category, "PostgreSQL does not support REPLACE INTO (use INSERT ... ON CONFLICT)");
            }
            if (context.IsPostgreSql && string.Equals(headWord, "USE", StringComparison.OrdinalIgnoreCase))
            {
                context.Warn(Category, "PostgreSQL does not support USE to switch database");
            }
            if (context.IsPostgreSql && context.ContainsSequence("ON", "DUPLICATE", "KEY"))
            {
                context.Warn(Category, "PostgreSQL does not support ON DUPLICATE KEY UPDATE (use ON CONFLICT DO UPDATE)");
            }
            if (context.IsPostgreSql && string.Equals(headWord, "TRUNCATE", StringComparison.OrdinalIgnoreCase)
                && context.ContainsName("AUTO_INCREMENT"))
            {
                context.Warn(Category, "PostgreSQL does not support TRUNCATE ... AUTO_INCREMENT");
            }
            if (context.IsPostgreSql && string.Equals(headWord, "ALTER", StringComparison.OrdinalIgnoreCase)
                && (context.ContainsName("MODIFY") || context.ContainsName("CHANGE")))
            {
                context.Warn(Category, "PostgreSQL does not support MODIFY/CHANGE COLUMN (use ALTER COLUMN ... TYPE / RENAME COLUMN)");
            }
            if (context.IsPostgreSql && HasMySqlUserVariable(context.Statement))
            {
                context.Warn(Category, "PostgreSQL does not support MySQL style @ user variables");
            }
            if (context.IsPostgreSql && (string.Equals(headWord, "SHOW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(headWord, "DESCRIBE", StringComparison.OrdinalIgnoreCase)))
            {
                context.Warn(Category, "MySQL statements SHOW/DESCRIBE are not supported in PostgreSQL");
            }
            if (context.IsPostgreSql && context.IsInsert && context.MatchWord(1, "SET"))
            {
                context.Warn(Category, "PostgreSQL does not support INSERT ... SET (use INSERT ... VALUES/SELECT)");
            }
            if (context.IsMySqlFamily && string.Equals(headWord, "TRUNCATE", StringComparison.OrdinalIgnoreCase)
                && context.ContainsName("WHERE"))
            {
                context.Warn(Category, "TRUNCATE does not support WHERE");
            }
            if (context.IsMySqlFamily && string.Equals(headWord, "UPDATE", StringComparison.OrdinalIgnoreCase)
                && UpdateHasFromAfterSet(context.Statement))
            {
                context.Warn(Category, "MySQL does not support UPDATE ... FROM");
            }
            if (context.IsPostgreSql && string.Equals(headWord, "UPDATE", StringComparison.OrdinalIgnoreCase)
                && UpdateHasTopLevelCommaBeforeSet(context.Statement))
            {
                context.Warn(Category, "PostgreSQL does not support multi-table UPDATE");
            }
            if (context.IsMySqlFamily && string.Equals(headWord, "INSERT", StringComparison.OrdinalIgnoreCase)
                && context.ContainsName("SET") && context.ContainsName("VALUES"))
            {
                context.Warn(Category, "INSERT cannot mix SET and VALUES forms");
            }
            if (context.IsMySqlFamily && string.Equals(headWord, "GRANT", StringComparison.OrdinalIgnoreCase)
                && context.ContainsName("IDENTIFIED"))
            {
                context.Warn(Category, "MySQL 8.0 does not allow GRANT ... IDENTIFIED BY to create users");
            }

            DetectTokenRules(context);
        }        internal void DetectTokenRules(SyntaxIssueContext context)
        {
            var version = context.Version;
            for (var i = 0; i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (context.IsPostgreSql && token.Kind == DdlTokenKind.Name && token.Quote == 96)
                {
                    context.Warn(Category, "PostgreSQL does not support backtick identifiers (use double quotes)");
                }
                if (context.IsMySqlFamily && token.Is("FULL") && context.MatchWord(i + 1, "OUTER")
                    && context.MatchWord(i + 2, "JOIN"))
                {
                    context.Warn(Category, "MySQL does not support FULL OUTER JOIN");
                }
                if (context.IsMySqlFamily && !context.Flags.Contains("window") && context.VersionBelow(8, 0)
                    && token.Kind == DdlTokenKind.Name
                    && (MySqlWindowFunctionNames.Contains(token.Value) || token.Is("OVER")))
                {
                    context.Flags.Add("window");
                    context.Warn(Category, "MySQL " + (version ?? "") + " does not support window functions (OVER requires 8.0+)");
                }
                if (context.IsPostgreSql && token.Is("LIMIT") && IsValueToken(context.At(i + 1))
                    && context.IsSymbol(i + 2, ",") && IsValueToken(context.At(i + 3)))
                {
                    context.Warn(Category, "PostgreSQL does not support LIMIT offset, count (use LIMIT count OFFSET offset)");
                }
                if (context.IsSelect && token.Kind == DdlTokenKind.Name && token.Is("RETURNING") && i > 0)
                {
                    context.Warn(Category, "SELECT does not support RETURNING (only INSERT/UPDATE/DELETE)");
                }
                if (context.IsMySqlFamily && token.Kind == DdlTokenKind.Symbol && token.Text == ":"
                    && context.IsSymbol(i + 1, ":"))
                {
                    context.Warn(Category, "MySQL does not support :: cast (use CAST)");
                }
                if (context.IsMySqlFamily && !context.Flags.Contains("setop") && token.Kind == DdlTokenKind.Name
                    && (token.Is("INTERSECT") || token.Is("EXCEPT")) && context.VersionBelow(8, 0, 31))
                {
                    context.Flags.Add("setop");
                    context.Warn(Category, "MySQL " + (version ?? "") + " does not support INTERSECT/EXCEPT (requires 8.0.31+)");
                }
                if (context.IsMySqlFamily && !context.Flags.Contains("regexp") && context.VersionBelow(8, 0)
                    && token.Kind == DdlTokenKind.Name
                    && (token.Is("REGEXP_REPLACE") || token.Is("REGEXP_SUBSTR")
                        || (token.Is("WITHIN") && context.ContainsName("GROUP"))))
                {
                    context.Flags.Add("regexp");
                    context.Warn(Category, "MySQL 5.7 has no " + token.Value + " (requires 8.0+)");
                }
                if (context.IsMySqlFamily && context.VersionBelow(8, 0, 14) && token.Is("LATERAL"))
                {
                    context.Warn(Category, "MySQL 5.7 does not support LATERAL derived tables (8.0.14+)");
                }
                if (context.IsMySqlFamily && context.VersionBelow(8, 0) && token.Is("JSON_TABLE"))
                {
                    context.Warn(Category, "MySQL 5.7 does not support JSON_TABLE (8.0+)");
                }
                if (context.IsMySqlFamily && !context.Flags.Contains("removed8") && context.VersionAtLeast(8, 0)
                    && token.Kind == DdlTokenKind.Name && MySqlRemovedFunctions8.Contains(token.Value))
                {
                    context.Flags.Add("removed8");
                    context.Warn(Category, "MySQL 8.0 removed function " + token.Value);
                }
                if (context.IsPostgreSql && !context.Flags.Contains("autoinc") && token.Kind == DdlTokenKind.Name
                    && token.Is("AUTO_INCREMENT"))
                {
                    context.Flags.Add("autoinc");
                    context.Warn(Category, "PostgreSQL does not support AUTO_INCREMENT (use GENERATED ... AS IDENTITY or SERIAL)");
                }
                if (!context.Flags.Contains("divzero") && token.Kind == DdlTokenKind.Symbol
                    && (token.Text == "/" || token.Text == "%") && IsLiteralZero(context.At(i + 1)))
                {
                    context.Flags.Add("divzero");
                    context.Warn(Category, context.IsPostgreSql
                        ? "Division by literal zero detected: will fail with division by zero"
                        : "Division by literal zero detected: may fail depending on sql_mode (ERROR_FOR_DIVISION_BY_ZERO)");
                }
            }
        }        internal static readonly HashSet<string> MySqlWindowFunctionNames = new HashSet<string>(
            new[]
            {
                "ROW_NUMBER", "RANK", "DENSE_RANK", "NTILE", "LAG", "LEAD", "FIRST_VALUE", "LAST_VALUE",
                "CUME_DIST", "PERCENT_RANK"
            }, StringComparer.OrdinalIgnoreCase);

        internal static readonly HashSet<string> MySqlRemovedFunctions8 = new HashSet<string>(
            new[]
            {
                "PASSWORD", "ENCODE", "DECODE", "DES_ENCRYPT", "DES_DECRYPT", "POLYGONFROMTEXT",
                "POINTFROMTEXT", "GEOMFROMTEXT", "AREA", "ASTEXT"
            }, StringComparer.OrdinalIgnoreCase);

        internal static readonly HashSet<string> PgOnlyFunctions = new HashSet<string>(
            new[] { "ARRAY_AGG", "GENERATE_SERIES" }, StringComparer.OrdinalIgnoreCase);

        internal static readonly HashSet<string> MySqlAggregates = new HashSet<string>(
            new[]
            {
                "SUM", "COUNT", "AVG", "MIN", "MAX", "GROUP_CONCAT", "STD", "STDDEV", "STDDEV_POP",
                "STDDEV_SAMP", "VAR_POP", "VAR_SAMP", "VARIANCE", "BIT_AND", "BIT_OR", "BIT_XOR",
                "JSON_ARRAYAGG", "JSON_OBJECTAGG"
            }, StringComparer.OrdinalIgnoreCase);

        internal static readonly HashSet<string> PgAggregates = new HashSet<string>(
            new[]
            {
                "SUM", "COUNT", "AVG", "MIN", "MAX", "STRING_AGG", "ARRAY_AGG", "BOOL_AND", "BOOL_OR",
                "EVERY"
            }, StringComparer.OrdinalIgnoreCase);

        internal static readonly string[] IndexAccessMethods = { "BTREE", "HASH", "GIN", "GIST", "BRIN", "SPGIST" };

        internal static bool IsAggregateName(bool isMySqlFamily, string word)
        {
            return isMySqlFamily ? MySqlAggregates.Contains(word ?? "") : PgAggregates.Contains(word ?? "");
        }

        internal static bool IsLiteralZero(DdlToken token)
        {
            return token != null && token.Kind == DdlTokenKind.Number && token.Text == "0";
        }

        internal static bool IsValueToken(DdlToken token)
        {
            return token != null
                && (token.Kind == DdlTokenKind.Number
                    || token.Kind == DdlTokenKind.Name
                    || token.Kind == DdlTokenKind.Literal);
        }

        private static bool HasMySqlUserVariable(IList<DdlToken> statement)
        {
            foreach (var token in statement)
            {
                if (token.Kind == DdlTokenKind.Name && token.Text != null
                    && token.Text.StartsWith("@", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool UpdateHasFromAfterSet(IList<DdlToken> statement)
        {
            var depth = 0;
            var seenSet = false;
            foreach (var token in statement)
            {
                if (token.Kind == DdlTokenKind.Symbol)
                {
                    if (token.Text == "(")
                    {
                        depth++;
                    }
                    else if (token.Text == ")")
                    {
                        depth--;
                    }
                }
                if (token.Kind != DdlTokenKind.Name)
                {
                    continue;
                }
                if (token.Is("SET") && !seenSet)
                {
                    seenSet = true;
                }
                else if (token.Is("FROM") && seenSet && depth == 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool UpdateHasTopLevelCommaBeforeSet(IList<DdlToken> statement)
        {
            var depth = 0;
            foreach (var token in statement)
            {
                if (token.Kind == DdlTokenKind.Symbol)
                {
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
                if (token.Kind == DdlTokenKind.Name && token.Is("SET"))
                {
                    return false;
                }
            }
            return false;
        }
    }
}