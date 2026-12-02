using System.Collections.Generic;
using System.Linq;
using System.Text;

using DbChronicle.Common.Enums;
using DbChronicle.Models;

namespace DbChronicle.Diagnostics
{
    public static class DiagnosticSummary
    {
        public static string Describe(IReadOnlyList<CompileDiagnostic> diagnostics)
        {
            if (diagnostics == null || diagnostics.Count == 0)
            {
                return "无诊断信息";
            }

            var errors = diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
            var warnings = diagnostics.Where(x => x.Severity == DiagnosticSeverity.Warning).ToList();

            var builder = new StringBuilder();
            builder.Append("共 ").Append(errors.Count).Append(" 个错误");
            if (warnings.Count > 0)
            {
                builder.Append("、").Append(warnings.Count).Append(" 个警告");
            }

            var located = errors.FirstOrDefault(x => x.Code == DiagnosticCodes.ChainBaselineMissing)
                ?? errors.FirstOrDefault();
            if (located != null)
            {
                builder.Append("；首要问题：").Append(located.ToString());
            }

            return builder.ToString();
        }
    }
}
