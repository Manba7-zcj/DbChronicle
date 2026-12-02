using System;
using System.Collections.Generic;

namespace DbChronicle.Compilation.Checks
{
    internal static class SyntaxShared
    {
        internal static readonly HashSet<string> ConstraintHeads = new HashSet<string>(
            new[] { "PRIMARY", "UNIQUE", "CONSTRAINT", "FOREIGN", "CHECK", "KEY", "INDEX" },
            StringComparer.OrdinalIgnoreCase);
    }
    internal sealed class DuplicateColumnDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.DuplicateColumn; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            for (var i = 1; i < context.Statement.Count; i++)
            {
                if (!context.Statement[i].Is("TABLE") || !context.Statement[i - 1].Is("CREATE"))
                {
                    continue;
                }
                var nameIdx = i + 1;
                while (nameIdx < context.Statement.Count && (context.Statement[nameIdx].Is("IF")
                    || context.Statement[nameIdx].Is("NOT") || context.Statement[nameIdx].Is("EXISTS")))
                {
                    nameIdx++;
                }
                if (!context.IsSymbol(nameIdx + 1, "("))
                {
                    return;
                }
                var closeIdx = context.FindMatchingParen(nameIdx + 1);
                if (closeIdx < 0)
                {
                    return;
                }
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var segStart = nameIdx + 2;
                var depth = 0;
                for (var j = nameIdx + 2; j <= closeIdx; j++)
                {
                    var token = context.Statement[j];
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
                            var dup = TakeSegmentColumn(context, segStart, j, seen);
                            if (dup != null)
                            {
                                context.Warn(Category, "Duplicate column name \"" + dup + "\" in CREATE TABLE");
                                return;
                            }
                            segStart = j + 1;
                        }
                    }
                }
                var last = TakeSegmentColumn(context, segStart, closeIdx, seen);
                if (last != null)
                {
                    context.Warn(Category, "Duplicate column name \"" + last + "\" in CREATE TABLE");
                }
                return;
            }
        }

        private static string TakeSegmentColumn(SyntaxIssueContext context, int start, int end,
            HashSet<string> seen)
        {
            for (var i = start; i < end && i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (token.Kind != DdlTokenKind.Name)
                {
                    continue;
                }
                if (SyntaxShared.ConstraintHeads.Contains(token.Value))
                {
                    return null;
                }
                return seen.Add(token.Value) ? null : token.Value;
            }
            return null;
        }
    }
    internal sealed class UnknownColumnDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.UnknownColumn; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            for (var i = 1; i < context.Statement.Count; i++)
            {
                if (!context.Statement[i].Is("TABLE") || !context.Statement[i - 1].Is("CREATE"))
                {
                    continue;
                }
                var nameIdx = i + 1;
                while (nameIdx < context.Statement.Count && (context.Statement[nameIdx].Is("IF")
                    || context.Statement[nameIdx].Is("NOT") || context.Statement[nameIdx].Is("EXISTS")))
                {
                    nameIdx++;
                }
                if (!context.IsSymbol(nameIdx + 1, "("))
                {
                    return;
                }
                var closeIdx = context.FindMatchingParen(nameIdx + 1);
                if (closeIdx < 0)
                {
                    return;
                }
                var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var segStart = nameIdx + 2;
                var depth = 0;
                for (var j = nameIdx + 2; j <= closeIdx; j++)
                {
                    var token = context.Statement[j];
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
                            CollectSegmentColumn(context, segStart, j, columns);
                            segStart = j + 1;
                        }
                    }
                }
                CollectSegmentColumn(context, segStart, closeIdx, columns);
                if (columns.Count == 0)
                {
                    return;
                }
                for (var j = nameIdx + 2; j <= closeIdx; j++)
                {
                    if (!context.Statement[j].Is("CHECK") || !context.IsSymbol(j + 1, "("))
                    {
                        continue;
                    }
                    var exprClose = context.FindMatchingParen(j + 1);
                    if (exprClose < 0)
                    {
                        continue;
                    }
                    for (var k = j + 2; k < exprClose; k++)
                    {
                        var reference = context.Statement[k];
                        if (reference.Kind != DdlTokenKind.Name || context.IsSymbol(k + 1, "(")
                            || reference.Is("TRUE") || reference.Is("FALSE") || reference.Is("NULL")
                            || reference.Is("AND") || reference.Is("OR") || reference.Is("NOT"))
                        {
                            continue;
                        }
                        if (!columns.Contains(reference.Value))
                        {
                            context.Warn(Category, "CHECK constraint references unknown column \""
                                + reference.Value + "\"");
                        }
                    }
                }
                return;
            }
        }

        private static void CollectSegmentColumn(SyntaxIssueContext context, int start, int end,
            HashSet<string> columns)
        {
            for (var i = start; i < end && i < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (token.Kind != DdlTokenKind.Name)
                {
                    continue;
                }
                if (SyntaxShared.ConstraintHeads.Contains(token.Value))
                {
                    return;
                }
                columns.Add(token.Value);
                return;
            }
        }
    }
    internal sealed class AggregateNestingDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.AggregateNesting; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            for (var i = 0; i + 1 < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (token.Kind != DdlTokenKind.Name || !UnsupportedFeatureDetector.IsAggregateName(context.IsMySqlFamily, token.Value)
                    || !context.IsSymbol(i + 1, "("))
                {
                    continue;
                }
                var closeIdx = context.FindMatchingParen(i + 1);
                if (closeIdx <= 0)
                {
                    continue;
                }
                for (var j = i + 2; j < closeIdx; j++)
                {
                    var inner = context.Statement[j];
                    if (inner.Kind == DdlTokenKind.Name && UnsupportedFeatureDetector.IsAggregateName(context.IsMySqlFamily, inner.Value)
                        && context.IsSymbol(j + 1, "("))
                    {
                        context.Warn(Category, "Aggregate function " + inner.Value + " cannot be nested inside " + token.Value);
                        break;
                    }
                }
            }
        }
    }

    internal sealed class MissingClauseDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.MissingClause; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            if (context.IsMySqlFamily && context.VersionAtLeast(8, 0)
                && context.ContainsName("JSON_TABLE") && !context.ContainsName("COLUMNS"))
            {
                context.Warn(Category, "JSON_TABLE requires a COLUMNS clause");
            }
        }
    }

    internal sealed class GroupingMisuseDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.GroupingMisuse; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            if (context.ContainsName("GROUPING") && !context.ContainsSequence("GROUP", "BY"))
            {
                context.Warn(Category, "GROUPING is only allowed in GROUP BY queries");
            }
        }
    }

    internal sealed class DistinctOnMismatchDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.DistinctOnMismatch; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            if (!context.IsPostgreSql || !context.IsSelect)
            {
                return;
            }
            for (var i = 0; i + 2 < context.Statement.Count; i++)
            {
                if (!context.Statement[i].Is("DISTINCT") || !context.Statement[i + 1].Is("ON")
                    || !context.IsSymbol(i + 2, "("))
                {
                    continue;
                }
                var closeIdx = context.FindMatchingParen(i + 2);
                if (closeIdx < 0)
                {
                    return;
                }
                var distinctName = context.At(i + 3);
                if (distinctName == null || distinctName.Kind != DdlTokenKind.Name)
                {
                    return;
                }
                var orderIdx = -1;
                for (var j = closeIdx + 1; j + 1 < context.Statement.Count; j++)
                {
                    if (context.Statement[j].Is("ORDER") && context.Statement[j + 1].Is("BY"))
                    {
                        orderIdx = j + 2;
                        break;
                    }
                }
                var orderName = context.At(orderIdx);
                if (orderName == null || orderName.Kind != DdlTokenKind.Name
                    || !string.Equals(orderName.Value, distinctName.Value, StringComparison.OrdinalIgnoreCase))
                {
                    context.Warn(Category, "SELECT DISTINCT ON expressions must match initial ORDER BY expressions");
                }
                return;
            }
        }
    }
}
