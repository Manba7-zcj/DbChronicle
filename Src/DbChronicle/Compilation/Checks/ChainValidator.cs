using System.Collections.Generic;
using System.Linq;

using DbChronicle.Compilation.Dialects;
using DbChronicle.Configuration;
using DbChronicle.Migrations.State;
using DbChronicle.Models;

namespace DbChronicle.Compilation.Checks
{
    public static class ChainValidator
    {
        public static IReadOnlyList<CompileDiagnostic> Validate(IReadOnlyList<ChangeUnit> units, DbChronicleConfig config,
            string baseVersion = null)
        {
            var baseline = ReleaseChecker.LatestBaseline(units);
            var baselineVersion = baseline == null ? null : (ReleaseChecker.BaselineVersionOf(baseline) ?? "0000000000");
            var chainUnits = units
                .Where(x => baseline == null
                    || ReferenceEquals(x, baseline)
                    || (x.IsBaseline ? false : string.CompareOrdinal(x.CurVersion ?? "", baselineVersion ?? "") > 0))
                .ToList();
            var referenceFloor = MaxVersion(baselineVersion, baseVersion);

            var diagnostics = new List<CompileDiagnostic>();
            diagnostics.AddRange(ReleaseChecker.Check(chainUnits, config, baseVersion));
            var dialect = config == null ? null : DialectFactory.Normalize(config.Database == null ? null : config.Database.Dialect);
            var version = config == null || config.Database == null ? null : config.Database.Version;
            diagnostics.AddRange(new ChangeChecker().Check(chainUnits, referenceFloor, dialect, version));
            return diagnostics;
        }

        private static string MaxVersion(string left, string right)
        {
            if (string.IsNullOrEmpty(left))
            {
                return string.IsNullOrEmpty(right) ? null : right;
            }

            if (string.IsNullOrEmpty(right) || string.CompareOrdinal(left, right) >= 0)
            {
                return left;
            }

            return right;
        }

        public static IReadOnlyList<CompileDiagnostic> ValidateRuntime(IReadOnlyList<ChangeUnit> units,
            DbChronicleConfig config, IReadOnlyList<AppliedChange> applied)
        {
            var diagnostics = new List<CompileDiagnostic>();
            diagnostics.AddRange(CapabilityChecker.Check(applied, config));
            diagnostics.AddRange(ReleaseChecker.CheckHoles(config, applied));
            diagnostics.AddRange(ReleaseChecker.CheckOrder(units, config, applied));
            return diagnostics;
        }
    }
}
