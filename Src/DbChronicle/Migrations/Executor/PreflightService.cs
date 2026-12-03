using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System;

using DbChronicle.Compilation.Checks;
using DbChronicle.Common.Enums;
using DbChronicle.Configuration;
using DbChronicle.Diagnostics;
using DbChronicle.Execution;
using DbChronicle.Models;
using DbChronicle.Parsing;

namespace DbChronicle.Migrations.Executor
{
    public static class PreflightService
    {
        public static PreflightResult Validate(DbChronicleConfig config, IReadOnlyList<ChangeUnit> units,
            string baseVersion, IDbExecutor executor, Action<string> log = null)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }
            if (executor == null)
            {
                throw new ArgumentNullException("executor");
            }

            var watch = Stopwatch.StartNew();
            var ordered = ChangeUnitLoader.Sort(units);
            var configuredDialect = NormalizeDialect(config.Database == null ? null : config.Database.Dialect);
            var executorDialect = NormalizeDialect(executor.DialectName);
            var compatible = string.Equals(executorDialect, configuredDialect, StringComparison.OrdinalIgnoreCase)
                || (configuredDialect == "mysql" && executorDialect == "mariadb")
                || (configuredDialect == "mariadb" && executorDialect == "mysql");
            if (!string.IsNullOrEmpty(configuredDialect) && !compatible)
            {
                throw new MigrationEnvironmentException("执行器方言（" + executor.DialectName + "）与配置方言（"
                    + config.Database.Dialect + "）不一致，拒绝预执行");
            }

            var diagnostics = ChainValidator.Validate(ordered, config, baseVersion);
            var errors = diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
            if (errors.Count > 0)
            {
                throw new ChainValidationException(
                    "预执行前变更链校验未通过：" + DiagnosticSummary.Describe(diagnostics),
                    diagnostics, ExitCodes.ChainInvalid);
            }

            var seed = BuildSeedUnits(ordered, baseVersion);
            var pending = ordered.Where(x => !x.IsBaseline && IsAfter(x.CurVersion, baseVersion)).ToList();
            if (seed.Count == 0 && pending.Count == 0)
            {
                throw new MigrationConfigurationException("未找到可预执行的变更单元：" + config.ResolveMigrationsPath());
            }

            // 无种子库：不做 SQL 执行校验（临时库回放），链校验已通过即可
            if (seed.Count == 0)
            {
                if (log != null)
                {
                    log("preflight skipped: no baseline, no seed SQL replay");
                }
                return new PreflightResult
                {
                    Success = true,
                    SeedUnits = 0,
                    PendingUnits = pending.Count,
                    Sql = ""
                };
            }

            if (pending.Count == 0)
            {
                return new PreflightResult
                {
                    Success = true,
                    SeedUnits = seed.Count,
                    Sql = ""
                };
            }

            ValidateSeedStructure(config, seed);

            if (log != null)
            {
                log("preflight: seed=" + seed.Count + " pending=" + pending.Count);
            }

            var result = new PreflightResult
            {
                SeedUnits = seed.Count,
                PendingUnits = pending.Count
            };
            var builder = new StringBuilder();
            var executed = 0;
            foreach (var unit in seed.Concat(pending))
            {
                var compiled = DbChronicleMigrator.CompileUnit(config, ordered, unit);
                if (compiled.HasErrors)
                {
                    throw new CompilationException(
                        "预执行编译失败：" + unit.Id + "；" + DiagnosticSummary.Describe(compiled.Diagnostics),
                        compiled.Diagnostics);
                }

                builder.AppendLine(compiled.Sql);
                var inUnit = 0;
                foreach (var statement in compiled.Statements)
                {
                    try
                    {
                        executor.Execute(statement.Text);
                    }
                    catch (Exception ex)
                    {
                        if (SqlErrorTolerance.IsDuplicateObject(ex))
                        {
                            if (log != null)
                            {
                                log("preflight skip duplicate object: " + statement.Text + " | " + ex.Message);
                            }
                        }
                        else
                        {
                            throw new StatementExecutionException(unit.Id, statement.Index, inUnit,
                                statement.Text, executed, compiled.Statements.Count, ex);
                        }
                    }

                    executed++;
                    inUnit++;
                }
            }

            result.ExecutedStatements = executed;
            result.Sql = builder.ToString();
            result.Success = true;
            if (log != null)
            {
                log("preflight replay finished: statements=" + executed + " elapsed=" + watch.ElapsedMilliseconds + "ms");
            }
            return result;
        }

        public static IReadOnlyList<string> BuildSeedSql(DbChronicleConfig config, IReadOnlyList<ChangeUnit> units,
            string baseVersion)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }

            var ordered = ChangeUnitLoader.Sort(units);
            var diagnostics = ChainValidator.Validate(ordered, config, baseVersion);
            var errors = diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
            if (errors.Count > 0)
            {
                throw new ChainValidationException(
                    "生成种子迭代库 SQL 前变更链校验未通过：" + DiagnosticSummary.Describe(diagnostics),
                    diagnostics, ExitCodes.ChainInvalid);
            }

            var seed = BuildSeedUnits(ordered, baseVersion);
            if (seed.Count == 0)
            {
                // 无种子库：种子 SQL 集合为空，不做 SQL 执行校验
                return new List<string>();
            }
            ValidateSeedStructure(config, seed);

            var pending = ordered.Where(x => !x.IsBaseline && IsAfter(x.CurVersion, baseVersion)).ToList();
            if (pending.Count == 0)
            {
                return new List<string>();
            }

            var statements = new List<string>();
            foreach (var unit in seed)
            {
                var compiled = DbChronicleMigrator.CompileUnit(config, ordered, unit);
                if (compiled.HasErrors)
                {
                    throw new CompilationException(
                        "种子迭代库编译失败：" + unit.Id + "；" + DiagnosticSummary.Describe(compiled.Diagnostics),
                        compiled.Diagnostics);
                }
                foreach (var statement in compiled.Statements)
                {
                    statements.Add(statement.Text);
                }
            }
            return statements;
        }

        private static IReadOnlyList<ChangeUnit> BuildSeedUnits(IReadOnlyList<ChangeUnit> ordered, string baseVersion)
        {
            var baseline = ReleaseChecker.LatestBaseline(ordered);
            if (baseline == null)
            {
                // 没有种子库就没有种子集合；历史单元不充当种子
                return new List<ChangeUnit>();
            }

            var baselineVersion = ReleaseChecker.BaselineVersionOf(baseline) ?? "0000000000";
            return ordered
                .Where(x => ReferenceEquals(x, baseline)
                    || (!x.IsBaseline
                        && string.CompareOrdinal(x.CurVersion ?? "", baselineVersion) > 0
                        && IsBeforeOrEqual(x.CurVersion, baseVersion)))
                .ToList();
        }

        private static void ValidateSeedStructure(DbChronicleConfig config, IReadOnlyList<ChangeUnit> seed)
        {
            if (seed.Count == 0 || config.Database == null || string.IsNullOrEmpty(config.Database.Dialect))
            {
                return;
            }

            var diagnostics = new ChangeChecker().Check(seed, null, config.Database.Dialect, config.Database.Version);
            var errors = diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
            if (errors.Count > 0)
            {
                throw new ChainValidationException(
                    "种子库结构校验未通过（从空库重演会与已建表冲突）：" + DiagnosticSummary.Describe(diagnostics),
                    diagnostics, ExitCodes.ChainInvalid);
            }
        }

        private static bool IsBeforeOrEqual(string version, string baseVersion)
        {
            return !string.IsNullOrEmpty(baseVersion) && string.CompareOrdinal(version ?? "", baseVersion) <= 0;
        }

        private static bool IsAfter(string version, string baseVersion)
        {
            return string.IsNullOrEmpty(baseVersion) || string.CompareOrdinal(version ?? "", baseVersion) > 0;
        }

        private static string NormalizeDialect(string dialect)
        {
            var name = (dialect ?? "").Trim().ToLowerInvariant();
            if (name == "pg" || name == "pgsql" || name == "postgresql")
            {
                return "postgresql";
            }
            return name;
        }
    }
}
