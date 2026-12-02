using System;
using System.Collections.Generic;

namespace DbChronicle.Compilation.Checks
{
    internal sealed class ReservedWordDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.ReservedWord; }
        }

        internal static readonly HashSet<string> MySqlReservedAlways = new HashSet<string>(
            new[] { "ORDER", "GROUPS" }, StringComparer.OrdinalIgnoreCase);

        internal static readonly HashSet<string> MySqlReserved8 = new HashSet<string>(
            new[]
            {
                "RANK", "SYSTEM", "LATERAL", "EMPTY", "GENERATED", "WINDOW", "CUME_DIST", "DENSE_RANK",
                "ROW_NUMBER", "NTILE", "LEAD", "LAG", "FIRST_VALUE", "LAST_VALUE", "NTH_VALUE", "PERCENT_RANK"
            }, StringComparer.OrdinalIgnoreCase);

        internal static readonly HashSet<string> PgReserved = new HashSet<string>(
            new[]
            {
                "USER", "ORDER", "LATERAL", "FILTER", "WITHIN", "GROUPING", "ORDINALITY", "OVER",
                "VALUES", "WINDOW", "CURRENT_USER"
            }, StringComparer.OrdinalIgnoreCase);

        public void Detect(SyntaxIssueContext context)
        {
            for (var i = 1; i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (token.Kind != DdlTokenKind.Name)
                {
                    continue;
                }
                var prev = context.Statement[i - 1];
                var next = context.At(i + 1);
                var isMysqlReserved = context.IsMySqlFamily
                    && (MySqlReservedAlways.Contains(token.Value)
                        || (context.VersionAtLeast(8, 0) && MySqlReserved8.Contains(token.Value)));
                var isPgReserved = context.IsPostgreSql && PgReserved.Contains(token.Value);
                if (!isMysqlReserved && !isPgReserved)
                {
                    continue;
                }
                if (next != null && next.Is("FROM")
                    && (prev.Is("SELECT") || (prev.Kind == DdlTokenKind.Symbol && prev.Text == ","))
                    && InsideSelectList(context, i))
                {
                    context.Warn(Category, "Reserved word \"" + token.Value + "\" used as column name needs quoting");
                    continue;
                }
                if (prev.Is("AS"))
                {
                    context.Warn(Category, "Reserved word \"" + token.Value + "\" used as alias needs quoting");
                    continue;
                }
                if (prev.Is("FROM") || (prev.Is("TABLE") && IsCreateOrDropContext(context.HeadWord)))
                {
                    context.Warn(Category, "Reserved word \"" + token.Value + "\" used as table name needs quoting");
                }
            }
        }

        private static bool InsideSelectList(SyntaxIssueContext context, int index)
        {
            for (var i = index - 1; i >= 0; i--)
            {
                var token = context.Statement[i];
                if (token.Is("SELECT"))
                {
                    return true;
                }
                if (token.Is("FROM"))
                {
                    return false;
                }
            }
            return false;
        }

        private static bool IsCreateOrDropContext(string headWord)
        {
            return string.Equals(headWord, "CREATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(headWord, "DROP", StringComparison.OrdinalIgnoreCase);
        }
    }
    internal sealed class StructuralSyntaxDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.StructuralSyntax; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            var depth = 0;
            for (var i = 0; i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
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
                    if (depth < 0)
                    {
                        context.Warn(Category, "Unbalanced parentheses: unexpected )");
                        return;
                    }
                }
            }
            if (depth != 0)
            {
                context.Warn(Category, "Unclosed parenthesis detected");
                return;
            }
            if (context.IsSelect && context.Statement.Count > 1 && context.Statement[1].Is("FROM"))
            {
                context.Warn(Category, "SELECT list is empty before FROM");
            }
            for (var i = 1; i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (token.Is("AS"))
                {
                    var next = context.At(i + 1);
                    if (next == null || next.Is("FROM") || next.Is("WHERE") || next.Is("ORDER")
                        || next.Is("GROUP") || next.Is("HAVING"))
                    {
                        context.Warn(Category, "Missing alias after AS");
                    }
                }
                if (!token.Is("FROM") || !context.IsSymbol(i + 1, "("))
                {
                    continue;
                }
                var firstInside = context.At(i + 2);
                if (firstInside == null || !firstInside.Is("SELECT"))
                {
                    continue;
                }
                var closeIdx = context.FindMatchingParen(i + 1);
                if (closeIdx < 0)
                {
                    continue;
                }
                var after = context.At(closeIdx + 1);
                if (after == null || after.Kind != DdlTokenKind.Name)
                {
                    context.Warn(Category, "Derived table must have an alias");
                }
            }
            for (var i = 1; i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (!token.Is("IN") || !context.IsSymbol(i + 1, "("))
                {
                    continue;
                }
                var prev = context.Statement[i - 1];
                if (prev.Kind == DdlTokenKind.Symbol && prev.Text == ")")
                {
                    continue;
                }
                var firstInside = context.At(i + 2);
                if (firstInside == null || !firstInside.Is("SELECT"))
                {
                    continue;
                }
                var closeIdx = context.FindMatchingParen(i + 1);
                if (closeIdx > 0 && context.HasTopLevelComma(i + 2, closeIdx))
                {
                    context.Warn(Category, "IN subquery must return a single column");
                }
            }
            for (var i = 0; i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (!token.Is("EXISTS") || !context.IsSymbol(i + 1, "("))
                {
                    continue;
                }
                var firstInside = context.At(i + 2);
                if (firstInside != null && firstInside.Kind == DdlTokenKind.Name && !firstInside.Is("SELECT"))
                {
                    context.Warn(Category, "EXISTS requires a subquery (SELECT ...)");
                }
            }
            if (string.Equals(context.HeadWord, "INSERT", StringComparison.OrdinalIgnoreCase) && !context.IsPostgreSql)
            {
                CheckInsertColumnCount(context, Category);
            }
            if (context.IsMySqlFamily && string.Equals(context.HeadWord, "LIMIT", StringComparison.OrdinalIgnoreCase))
            {
                CheckLimitExpression(context, Category);
            }
        }        private static void CheckInsertColumnCount(SyntaxIssueContext context, string category)
        {
            var depth = 0;
            var columnCount = -1;
            var sawColumns = false;
            var sawValues = false;
            var valueCount = -1;
            var i = 0;
            while (i < context.Statement.Count)
            {
                var token = context.Statement[i];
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
                if (token.Kind == DdlTokenKind.Name && token.Is("VALUES") && depth <= 1)
                {
                    sawValues = true;
                    var open = context.At(i + 1);
                    if (open != null && open.Kind == DdlTokenKind.Symbol && open.Text == "(")
                    {
                        var tupleClose = context.FindMatchingParen(i + 1);
                        if (tupleClose > 0)
                        {
                            valueCount = CountTopLevelItems(context, i + 2, tupleClose);
                        }
                    }
                    break;
                }
                if (token.Kind == DdlTokenKind.Symbol && token.Text == "(" && depth == 1 && !sawValues && !sawColumns)
                {
                    sawColumns = true;
                    var closeIdx = context.FindMatchingParen(i);
                    if (closeIdx > 0)
                    {
                        columnCount = CountTopLevelItems(context, i + 1, closeIdx);
                    }
                }
                i++;
            }
            if (sawColumns && sawValues && columnCount > 0 && valueCount > 0 && columnCount != valueCount)
            {
                context.Warn(category, "Column count (" + columnCount + ") does not match value count ("
                    + valueCount + ")");
            }
        }

        private static int CountTopLevelItems(SyntaxIssueContext context, int start, int end)
        {
            var depth = 0;
            var items = 1;
            for (var i = start; i < end && i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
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
                    items++;
                }
            }
            return items;
        }

        private static void CheckLimitExpression(SyntaxIssueContext context, string category)
        {
            for (var i = 0; i < context.Statement.Count; i++)
            {
                if (!context.Statement[i].Is("LIMIT"))
                {
                    continue;
                }
                var next = context.At(i + 1);
                if (next == null || next.Kind != DdlTokenKind.Number)
                {
                    context.Warn(category, "LIMIT requires integer constants");
                    continue;
                }
                var after = context.At(i + 2);
                if (after == null)
                {
                    continue;
                }
                if (after.Kind == DdlTokenKind.Symbol && after.Text == ",")
                {
                    continue;
                }
                if (after.Is("OFFSET"))
                {
                    continue;
                }
                context.Warn(category, "LIMIT requires integer constants (expressions are not allowed)");
            }
        }
    }
}