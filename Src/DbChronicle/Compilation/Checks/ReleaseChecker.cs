using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System;

using DbChronicle.Common.Enums;
using DbChronicle.Configuration;
using DbChronicle.Diagnostics;
using DbChronicle.Migrations.State;
using DbChronicle.Models;

namespace DbChronicle.Compilation.Checks
{
    public static class ReleaseChecker
    {
        private const string BaselineVersion = "0000000000";

        public static string BaselineVersionOf(ChangeUnit unit)
        {
            if (unit == null)
            {
                return null;
            }

            var name = string.IsNullOrEmpty(unit.SourcePath) ? "" : Path.GetFileName(unit.SourcePath);
            if (name.Length >= 15
                && name.EndsWith("_baseline.xml", StringComparison.OrdinalIgnoreCase))
            {
                var prefix = name.Substring(0, 10);
                if (prefix.All(char.IsDigit))
                {
                    return prefix;
                }
            }

            return string.IsNullOrEmpty(unit.CurVersion) ? null : unit.CurVersion;
        }

        public static ChangeUnit LatestBaseline(IReadOnlyList<ChangeUnit> units)
        {
            if (units == null)
            {
                return null;
            }

            return units
                .Where(x => x.IsBaseline)
                .OrderBy(x => BaselineVersionOf(x) ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Id ?? "", StringComparer.OrdinalIgnoreCase)
                .LastOrDefault();
        }

        public static IReadOnlyList<CompileDiagnostic> Check(IReadOnlyList<ChangeUnit> units, DbChronicleConfig config,
            string baseVersion = null)
        {
            var diagnostics = new List<CompileDiagnostic>();
            CheckVersionChain(units, baseVersion, diagnostics);
            CheckLateSubmission(units, config, baseVersion, diagnostics);
            CheckManifests(units, config, diagnostics);
            return diagnostics;
        }

        public static IReadOnlyList<CompileDiagnostic> CheckHoles(DbChronicleConfig config,
            IReadOnlyList<AppliedChange> applied)
        {
            var diagnostics = new List<CompileDiagnostic>();
            var store = new ReleaseManifestStore(config);
            var appliedIds = new HashSet<string>(
                applied.Where(x => !x.HasFailure).Select(x => x.ChangeId),
                StringComparer.OrdinalIgnoreCase);

            foreach (var manifest in store.LoadAll())
            {
                if (manifest.Units.Count == 0)
                {
                    continue;
                }

                var missing = manifest.Units.Where(x => !appliedIds.Contains(x.Id)).Select(x => x.Id).ToList();
                if (missing.Count == 0 || missing.Count == manifest.Units.Count)
                {
                    continue;
                }

                diagnostics.Add(Error(DiagnosticCodes.ReleaseHole, null, null,
                    "版本空洞：release " + manifest.Name + " 已应用 " + (manifest.Units.Count - missing.Count)
                    + "/" + manifest.Units.Count + "，缺失：" + string.Join(", ", missing)));
            }

            return diagnostics;
        }

        public static IReadOnlyList<CompileDiagnostic> CheckOrder(IReadOnlyList<ChangeUnit> units,
            DbChronicleConfig config, IReadOnlyList<AppliedChange> applied)
        {
            var diagnostics = new List<CompileDiagnostic>();
            AppliedChange max = null;
            foreach (var record in applied.Where(x => !x.HasFailure && !string.IsNullOrEmpty(x.CurVersion)))
            {
                if (max == null || Compare(record.CurVersion, record.ChangeId, max.CurVersion, max.ChangeId) > 0)
                {
                    max = record;
                }
            }

            if (max == null)
            {
                return diagnostics;
            }

            var appliedIds = new HashSet<string>(
                applied.Where(x => !x.HasFailure).Select(x => x.ChangeId),
                StringComparer.OrdinalIgnoreCase);
            var unapplied = units
                .Where(x => !appliedIds.Contains(x.Id) && !x.IsBaseline && !string.IsNullOrEmpty(x.CurVersion))
                .ToList();

            foreach (var unit in unapplied.Where(x => Compare(x.CurVersion, x.Id, max.CurVersion, max.ChangeId) < 0))
            {
                var message = "升级顺序倒挂：待应用单元 " + unit.Id + "（curVersion " + unit.CurVersion
                    + "）低于已应用最高版本 " + max.CurVersion + " / " + max.ChangeId
                    + "；请改用新 curVersion，或显式接受迟交";
                diagnostics.Add(config.Options.AllowLateSubmission
                    ? Warning(DiagnosticCodes.LateSubmissionPatch, unit.Id, message)
                    : Error(DiagnosticCodes.UpgradeOrderRegression, unit.Id, null, message));
            }

            foreach (var unit in unapplied.Where(x => string.Equals(x.CurVersion, max.CurVersion, StringComparison.OrdinalIgnoreCase)))
            {
                diagnostics.Add(Error(DiagnosticCodes.DuplicateVersion, unit.Id, null,
                    "新单元版本与已应用最高版本相同：" + unit.CurVersion + "，请改用新的小时版本"));
            }

            foreach (var unit in unapplied)
            {
                if (string.IsNullOrEmpty(unit.PreVersion)
                    || string.Compare(unit.CurVersion, max.CurVersion, StringComparison.OrdinalIgnoreCase) <= 0)
                {
                    continue;
                }

                if (!string.Equals(unit.PreVersion, max.CurVersion, StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add(Error(DiagnosticCodes.VersionChainMismatch, unit.Id, null,
                        "preVersion 与已应用最高版本不一致：声明=" + unit.PreVersion + "，实际=" + max.CurVersion));
                }
            }

            return diagnostics;
        }

        private static int Compare(string releaseA, string idA, string releaseB, string idB)
        {
            var byRelease = string.Compare(releaseA ?? "", releaseB ?? "", StringComparison.OrdinalIgnoreCase);
            return byRelease != 0
                ? byRelease
                : string.Compare(idA ?? "", idB ?? "", StringComparison.OrdinalIgnoreCase);
        }

        private static void CheckLateSubmission(IReadOnlyList<ChangeUnit> units, DbChronicleConfig config,
            string baseVersion, List<CompileDiagnostic> diagnostics)
        {
            foreach (var unit in units)
            {
                if (unit.IsBaseline || !IsPending(unit, baseVersion))
                {
                    continue;
                }

                DateTime releaseDate;
                if (!TryParseVersion(unit.CurVersion, out releaseDate))
                {
                    continue;
                }

                DateTime idDate;
                if (!TryParseIdVersion(unit.Id, out idDate) || idDate <= releaseDate)
                {
                    continue;
                }

                var patch = unit.LateSubmission || IsPatchFile(unit);
                if (patch || config.Options.AllowLateSubmission)
                {
                    diagnostics.Add(Warning(DiagnosticCodes.LateSubmissionPatch, unit.Id,
                        "迟交（补丁）：id 日期 " + idDate.ToString("yyyyMMddHH", CultureInfo.InvariantCulture)
                        + " 晚于 curVersion " + unit.CurVersion + "，请确认已通过 depends 指向同版本单元"));
                }
                else
                {
                    diagnostics.Add(Error(DiagnosticCodes.LateSubmission, unit.Id, null,
                        "迟交：id 日期 " + idDate.ToString("yyyyMMddHH", CultureInfo.InvariantCulture)
                        + " 晚于 curVersion " + unit.CurVersion + "；请改用新 curVersion，或声明 lateSubmission=\"true\" / 文件名带 _fix_ / _patch_"));
                }
            }
        }

        private static void CheckManifests(IReadOnlyList<ChangeUnit> units, DbChronicleConfig config,
            List<CompileDiagnostic> diagnostics)
        {
            var store = new ReleaseManifestStore(config);
            foreach (var manifest in store.LoadAll())
            {
                var inChain = units
                    .Where(x => string.Equals(x.CurVersion, manifest.Name, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var byId = new Dictionary<string, ChangeUnit>(StringComparer.OrdinalIgnoreCase);
                foreach (var unit in inChain)
                {
                    byId[unit.Id] = unit;
                }

                var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in manifest.Units)
                {
                    declared.Add(item.Id);
                    ChangeUnit unit;
                    if (!byId.TryGetValue(item.Id, out unit))
                    {
                        diagnostics.Add(Error(DiagnosticCodes.ReleaseManifestDrift, item.Id, null,
                            "封版清单中的单元文件缺失：release " + manifest.Name + " / " + item.Id));
                        continue;
                    }

                    if (!string.Equals(unit.Checksum, item.Checksum, StringComparison.OrdinalIgnoreCase))
                    {
                        diagnostics.Add(Error(DiagnosticCodes.ReleaseManifestDrift, item.Id, null,
                            "已封版单元被修改（checksum 不一致）：release " + manifest.Name + " / " + item.Id));
                    }
                }

                foreach (var unit in inChain)
                {
                    if (!declared.Contains(unit.Id))
                    {
                        diagnostics.Add(Error(DiagnosticCodes.ReleaseManifestDrift, unit.Id, null,
                            "封版后新增的单元（不在清单中）：release " + manifest.Name + " / " + unit.Id));
                    }
                }
            }
        }

        private static void CheckVersionChain(IReadOnlyList<ChangeUnit> units, string baseVersion,
            List<CompileDiagnostic> diagnostics)
        {
            var ordered = units
                .OrderBy(x => x.CurVersion ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Id ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();
            var baseline = ordered.Where(x => x.IsBaseline).LastOrDefault();
            var baselineVersion = baseline == null ? null : (BaselineVersionOf(baseline) ?? BaselineVersion);
            var pending = ordered
                .Where(x => !x.IsBaseline && (baseline == null
                    || string.CompareOrdinal(x.CurVersion ?? "", baselineVersion ?? "") > 0))
                .ToList();
            if (pending.Count == 0)
            {
                return;
            }

            var baseValue = (baseVersion ?? "").Trim();
            var hasBase = !string.IsNullOrEmpty(baseValue);
            var lowVersionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (hasBase)
            {
                foreach (var unit in ordered)
                {
                    if (!unit.IsBaseline && !string.IsNullOrEmpty(unit.CurVersion)
                        && string.CompareOrdinal(unit.CurVersion, baseValue) <= 0)
                    {
                        lowVersionIds.Add(unit.Id);
                    }
                }
            }

            var previousVersion = baseline != null ? baselineVersion : (hasBase ? baseValue : "");
            var previousUnit = baseline == null ? "" : baseline.Id;
            var seenVersions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < pending.Count; i++)
            {
                var unit = pending[i];
                if (!string.IsNullOrEmpty(unit.CurVersion) && !seenVersions.Add(unit.CurVersion))
                {
                    diagnostics.Add(Error(DiagnosticCodes.DuplicateVersion, unit.Id, null,
                        "同一小时版本重复：" + unit.CurVersion + "，请修改文件名 / id / curVersion 使用新的小时版本"));
                }

                if (i == 0 && baseline == null
                    && string.Equals(unit.PreVersion, BaselineVersion, StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add(Error(DiagnosticCodes.ChainBaselineMissing, unit.Id, null,
                        "变更链缺少基线锚点：单元 " + unit.Id + " 声明 preVersion=" + BaselineVersion
                        + " 作为链起点，但该单元不是基线（curVersion 不是 0000000000，文件名也不是 *_baseline.xml），"
                        + "变更链中也不存在基线单元；请先用 scan-db / scan 生成 0000000000_baseline.xml，"
                        + "或把该单元改造为基线，否则编译结果无法从空库重演"));
                }

                if (!string.IsNullOrEmpty(unit.PreVersion)
                    && !string.IsNullOrEmpty(previousVersion)
                    && !string.Equals(unit.PreVersion, previousVersion, StringComparison.OrdinalIgnoreCase))
                {
                    if (lowVersionIds.Contains(previousUnit))
                    {
                        diagnostics.Add(Error(DiagnosticCodes.VersionChainMismatch, previousUnit, null,
                            "变更单元版本 " + previousVersion + " 低于当前数据库版本 " + baseValue
                            + "，却出现在更新目录中并挡在单元 " + unit.Id + " 前面：后者声明 preVersion="
                            + unit.PreVersion + "，实际应接 " + previousVersion
                            + "；请移出该低版本单元，或改用新的 curVersion 并同步修正后续单元"));
                    }
                    else
                    {
                        var expected = baseline != null && i == 0
                            ? "种子库 " + previousUnit + " 的版本 " + previousVersion
                            : (string.IsNullOrEmpty(previousUnit)
                                ? "当前数据库版本 " + baseValue
                                : "前一个变更单元 " + previousUnit + " 的 curVersion " + previousVersion);
                        diagnostics.Add(Error(DiagnosticCodes.VersionChainMismatch, unit.Id, null,
                            "preVersion 与升级链不连续：本单元声明 " + unit.PreVersion + "，应为" + expected
                            + "；请按版本号顺序补齐或修正 preVersion"));
                    }
                }

                previousVersion = unit.CurVersion;
                previousUnit = unit.Id;
            }
        }

        private static bool IsPending(ChangeUnit unit, string baseVersion)
        {
            if (string.IsNullOrEmpty(baseVersion))
            {
                return true;
            }

            return string.CompareOrdinal(unit.CurVersion ?? "", baseVersion) > 0;
        }

        private static bool IsAfterBaseline(ChangeUnit unit, string baselineVersion)
        {
            if (string.IsNullOrEmpty(baselineVersion) || baselineVersion == BaselineVersion)
            {
                return true;
            }

            return string.CompareOrdinal(unit.CurVersion ?? "", baselineVersion) > 0;
        }

        private static bool TryParseVersion(string version, out DateTime value)
        {
            var text = (version ?? "").Trim();
            return DateTime.TryParseExact(text, "yyyyMMddHH", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out value);
        }

        private static bool TryParseIdVersion(string id, out DateTime value)
        {
            value = default(DateTime);
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            var text = "";
            if (id.Length >= 10 && id.Substring(0, 10).All(char.IsDigit))
            {
                text = id.Substring(0, 10);
            }
            else if (id.Length >= 11 && id[8] == '_')
            {
                text = id.Substring(0, 8) + id.Substring(9, 2);
            }

            return !string.IsNullOrEmpty(text)
                && DateTime.TryParseExact(text, "yyyyMMddHH", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out value);
        }

        private static bool IsPatchFile(ChangeUnit unit)
        {
            if (string.IsNullOrEmpty(unit.SourcePath))
            {
                return false;
            }

            var fileName = Path.GetFileName(unit.SourcePath) ?? "";
            return fileName.Contains("_fix_") || fileName.Contains("_patch_") || fileName.StartsWith("fix_")
                || fileName.StartsWith("patch_");
        }

        private static CompileDiagnostic Error(string code, string changeId, string table, string message)
        {
            return new CompileDiagnostic
            {
                Code = code,
                Severity = DiagnosticSeverity.Error,
                ChangeId = changeId,
                Table = table,
                Message = message
            };
        }

        private static CompileDiagnostic Warning(string code, string changeId, string message)
        {
            return new CompileDiagnostic
            {
                Code = code,
                Severity = DiagnosticSeverity.Warning,
                ChangeId = changeId,
                Message = message
            };
        }
    }
}
