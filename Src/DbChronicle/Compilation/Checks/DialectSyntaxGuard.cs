using System;
using System.Collections.Generic;

using DbChronicle.Common.Enums;
using DbChronicle.Diagnostics;
using DbChronicle.Models;

namespace DbChronicle.Compilation.Checks
{
    /// <summary>
    /// 方言语法预检调度器：按"错误类型"注册检测器（ISyntaxIssueDetector），逐类型扫描语句。
    /// 检测器清单见 SyntaxIssueRegistry；错误分类见 SyntaxIssueCategory。
    /// </summary>
    internal static class DialectSyntaxGuard
    {
        internal static void Check(string dialect, string version, IList<DdlToken> statement, DialectDdlModel model,
            string changeId, string table, List<CompileDiagnostic> sink)
        {
            if (statement == null || statement.Count == 0 || sink == null)
            {
                return;
            }

            var headWord = statement[0].Kind == DdlTokenKind.Name ? statement[0].Value : "";
            var head = headWord.ToUpperInvariant();

            if (HasUnclosedQuote(statement))
            {
                sink.Add(new CompileDiagnostic
                {
                    Code = DiagnosticCodes.DialectSyntaxUnsupported,
                    Severity = DiagnosticSeverity.Warning,
                    ChangeId = changeId,
                    Table = table,
                    Message = "Dialect syntax precheck [unclosed-quote]: unclosed backtick or string quote"
                });
                return;
            }

            var context = new SyntaxIssueContext
            {
                Dialect = dialect,
                Version = version,
                Statement = statement,
                Model = model,
                ChangeId = changeId,
                Table = table,
                Sink = sink,
                HeadWord = headWord,
                IsSelect = head == "SELECT",
                IsInsert = head == "INSERT",
                IsMySqlFamily = dialect == "mysql" || dialect == "mariadb",
                IsPostgreSql = dialect == "postgresql"
            };

            SyntaxIssueRegistry.RunAll(context);
        }

        private static bool HasUnclosedQuote(IList<DdlToken> statement)
        {
            foreach (var token in statement)
            {
                if (token.Kind == DdlTokenKind.Symbol && token.Text == DdlToken.UnclosedQuoteMarker)
                {
                    return true;
                }
            }
            return false;
        }
    }
}