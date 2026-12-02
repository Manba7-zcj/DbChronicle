using System;
using System.Collections.Generic;

namespace DbChronicle.Compilation.Checks
{
    internal sealed class UnknownFunctionDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.UnknownFunction; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            if (string.Equals(context.HeadWord, "CREATE", StringComparison.OrdinalIgnoreCase)
                && (context.ContainsName("FUNCTION") || context.ContainsName("PROCEDURE")))
            {
                return;
            }
            if (!context.IsMySqlFamily && !context.IsPostgreSql)
            {
                return;
            }
            var warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i + 1 < context.Statement.Count; i++)
            {
                var token = context.Statement[i];
                if (token.Kind != DdlTokenKind.Name)
                {
                    continue;
                }
                if (!context.IsSymbol(i + 1, "("))
                {
                    continue;
                }
                if (BuiltinFunctionWhitelists.IsExcludedCallPrefix(token.Value))
                {
                    continue;
                }
                if (i > 0)
                {
                    var prev = context.Statement[i - 1];
                    if (prev.Is("INTO") || prev.Is("TABLE") || prev.Is("ON") || prev.Is("REFERENCES") || prev.Is("CALL"))
                    {
                        continue;
                    }
                }
                var fn = token.Value;
                if (warned.Contains(fn))
                {
                    continue;
                }
                bool known;
                if (context.IsMySqlFamily)
                {
                    if (context.VersionAtLeast(8, 0)
                        && UnsupportedFeatureDetector.MySqlRemovedFunctions8.Contains(fn))
                    {
                        continue;
                    }
                    known = BuiltinFunctionWhitelists.MySql.Contains(fn);
                }
                else
                {
                    known = BuiltinFunctionWhitelists.PostgreSql.Contains(fn);
                }
                if (known)
                {
                    continue;
                }
                if (context.Model != null && context.Model.HasRoutine(fn))
                {
                    continue;
                }
                warned.Add(fn);
                context.Warn(Category, "Function " + fn
                    + " is not a known builtin function (custom function? verify it exists in the database)");
            }
        }
    }

    internal sealed class UnknownRoutineDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.UnknownRoutine; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            if (!context.IsMySqlFamily || !string.Equals(context.HeadWord, "CALL", StringComparison.OrdinalIgnoreCase)
                || context.Statement.Count <= 1 || context.Statement[1].Kind != DdlTokenKind.Name)
            {
                return;
            }
            var procName = context.Statement[1].Value;
            if (context.Model == null || !context.Model.HasRoutine(procName))
            {
                context.Warn(Category, "Procedure " + procName
                    + " is not defined in this chain (CALL); verify it exists in the database");
            }
        }
    }

    internal sealed class UnknownAccessMethodDetector : ISyntaxIssueDetector
    {
        public string Category
        {
            get { return SyntaxIssueCategory.UnknownAccessMethod; }
        }

        public void Detect(SyntaxIssueContext context)
        {
            if (!context.IsPostgreSql || !string.Equals(context.HeadWord, "CREATE", StringComparison.OrdinalIgnoreCase)
                || !context.ContainsName("INDEX"))
            {
                return;
            }
            for (var i = 0; i + 1 < context.Statement.Count; i++)
            {
                if (!context.Statement[i].Is("USING"))
                {
                    continue;
                }
                var method = context.Statement[i + 1];
                if (method.Kind != DdlTokenKind.Name)
                {
                    continue;
                }
                var known = false;
                foreach (var candidate in UnsupportedFeatureDetector.IndexAccessMethods)
                {
                    if (string.Equals(method.Value, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        known = true;
                        break;
                    }
                }
                if (!known)
                {
                    context.Warn(Category, "Unknown index access method \"" + method.Value
                        + "\" (btree/hash/gin/gist/brin/spgist)");
                }
            }
        }
    }
}