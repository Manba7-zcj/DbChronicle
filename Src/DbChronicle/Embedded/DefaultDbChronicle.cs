using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System;

using DbChronicle.Common.Enums;
using DbChronicle.Compilation.Checks;
using DbChronicle.Configuration;
using DbChronicle.Diagnostics;
using DbChronicle.Execution;
using DbChronicle.Migrations.Executor;
using DbChronicle.Migrations.State;
using DbChronicle.Models;
using DbChronicle.Parsing;

namespace DbChronicle.Embedded
{
    internal sealed class DefaultDbChronicle : IDbChronicle
    {
        private static readonly ConcurrentDictionary<string, object> UpgradeGates =
            new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        private readonly IDbExecutor _executor;
        private readonly DbChronicleOptions _options;
        private readonly DbChronicleConfig _config;
        private readonly IReadOnlyList<XmlDocument> _changeUnits;

        public DefaultDbChronicle(IDbExecutor executor, DbChronicleOptions options)
        {
            _executor = executor;
            _options = options;
            _changeUnits = options.ChangeUnits == null ? null : new List<XmlDocument>(options.ChangeUnits);

            if (options.Config != null)
            {
                _config = options.Config;
            }
            else if (!string.IsNullOrEmpty(options.ConfigPath))
            {
                _config = ConfigLoader.Load(ResolveConfigPath(options.ConfigPath));
            }
            else
            {
                _config = ConfigLoader.CreateDefaultForDialect(executor.DialectName);
            }
            if (_config.BaseDirectory == null)
            {
                _config.BaseDirectory = DbChronicleUserDirectory.Current;
            }
            if (string.IsNullOrWhiteSpace(_config.Database == null ? null : _config.Database.Dialect))
            {
                throw new ArgumentException("必须指定数据库类型（Database.Dialect），不能依赖默认值", "options");
            }
        }

        public DbChronicleConfig Config
        {
            get { return _config; }
        }

        #region LoadUnits

        public IReadOnlyList<ChangeUnit> LoadUnits()
        {
            if (_changeUnits != null)
            {
                return new ChangeUnitLoader(_config, _changeUnits).LoadAll();
            }
            return new ChangeUnitLoader(_config).LoadAll();
        }


        #endregion

        #region DBUpgrade

        public DbUpgradeResult DbUpgrade(DbUpgradeOptions options)
        {
            var upgradeOptions = options ?? new DbUpgradeOptions();
            var gate = UpgradeGates.GetOrAdd(_config.ResolveVersionLogPath(), _ => new object());
            lock (gate)
            {
                return DbUpgradeCore(upgradeOptions);
            }
        }

        private DbUpgradeResult DbUpgradeCore(DbUpgradeOptions upgradeOptions)
        {
            if (!upgradeOptions.DryRun && _options.Log != null
                && (string.IsNullOrEmpty(upgradeOptions.ConnectionString) || upgradeOptions.LockFactory == null))
            {
                _options.Log("警告：未同时提供 ConnectionString 与 LockFactory，跨进程互斥未启用；多实例部署请务必提供两者");
            }
            //加载逻辑单元
            var units = LoadUnits();
            //存在临时库则进行Sql正确性校验
            if (!upgradeOptions.DryRun && upgradeOptions.PreflightExecutor != null)
            {
                if (ReferenceEquals(upgradeOptions.PreflightExecutor, _executor))
                {
                    throw new MigrationConfigurationException("临时库执行器与实际库执行器不能是同一个实例");
                }

                var preflightApplied = new VersionStore(_config).LoadAll();
                var baseVersion = upgradeOptions.CurDBVersion;
                if (string.IsNullOrWhiteSpace(baseVersion))
                {
                    baseVersion = preflightApplied
                        .Where(x => !x.HasFailure && !string.IsNullOrEmpty(x.CurVersion))
                        .Select(x => x.CurVersion)
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .LastOrDefault();
                }
                PreflightService.Validate(_config, units, baseVersion, upgradeOptions.PreflightExecutor, _options.Log);
            }
            //构建升级执行器
            var executor = new SchemaExecutor(_config, null, upgradeOptions.LockFactory);
            var applied = executor.ApplyWith(_executor, units, new ApplyOptions
            {
                ConnectionString = upgradeOptions.ConnectionString,
                AppliedBy = string.IsNullOrEmpty(upgradeOptions.AppliedBy)
                    ? Environment.UserName
                    : upgradeOptions.AppliedBy,
                DryRun = upgradeOptions.DryRun,
                Restart = upgradeOptions.Restart,
                MarkAppliedChangeId = upgradeOptions.MarkAppliedChangeId,
                ContinueOnError = upgradeOptions.ContinueOnError,
                CurDBVersion = upgradeOptions.CurDBVersion,
                LockTimeoutSeconds = upgradeOptions.LockTimeoutSeconds > 0
                    ? upgradeOptions.LockTimeoutSeconds
                    : _config.Options.LockTimeoutSeconds,
                Log = _options.Log
            });

            return new DbUpgradeResult
            {
                Success = applied.Success,
                AppliedCount = applied.AppliedCount,
                SkippedCount = applied.SkippedCount,
                Sql = applied.Sql,
                Message = applied.Message,
                ExitCode = applied.ExitCode,
                Failures = applied.Failures.ToList(),
                FailedCount = applied.FailedCount,
                Diagnostics = applied.Diagnostics.ToList()
            };
        }

        #endregion

        #region Compile

        public string Compile(string changeId = null)
        {
            var units = LoadUnits();
            if (units.Count == 0)
            {
                var source = _changeUnits != null
                    ? "（外部传入的变更单元 XML 列表为空）"
                    : _config.ResolveMigrationsPath();
                throw new InvalidOperationException("未找到变更单元：" + source);
            }


            var chainDiagnostics = ChainValidator.Validate(units, _config);
            var chainErrors = chainDiagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
            if (chainErrors.Count > 0)
            {
                throw new ChainValidationException(
                    "编译失败（变更链校验未通过）：" + DiagnosticSummary.Describe(chainDiagnostics),
                    chainDiagnostics, DbChronicle.Diagnostics.ExitCodes.ChainInvalid);
            }

            if (_options.Log != null)
            {
                foreach (var diagnostic in chainDiagnostics)
                {
                    _options.Log(diagnostic.ToString());
                }
            }

            IReadOnlyList<ChangeUnit> targets = units;
            if (!string.IsNullOrEmpty(changeId))
            {
                targets = units
                    .Where(x => string.Equals(x.Id, changeId, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (targets.Count == 0)
                {
                    throw new InvalidOperationException("未找到变更单元：" + changeId);
                }
            }

            var builder = new StringBuilder();
            var errors = new List<CompileDiagnostic>();
            foreach (var unit in targets)
            {
                var result = DbChronicleMigrator.CompileUnit(_config, units, unit);
                builder.AppendLine(result.Sql);
                foreach (var diagnostic in result.Diagnostics)
                {
                    if (diagnostic.Severity == DiagnosticSeverity.Error)
                    {
                        errors.Add(diagnostic);
                        continue;
                    }

                    if (_options.Log != null)
                    {
                        _options.Log(diagnostic.ToString());
                    }
                }
            }

            if (errors.Count > 0)
            {
                throw new CompilationException(
                    "编译失败：" + string.Join("；", errors.Select(x => x.ToString())), errors);
            }

            return builder.ToString();
        }

        #endregion

        #region Check

        public IReadOnlyList<CompileDiagnostic> Check()
        {
            var units = LoadUnits();
            var diagnostics = new List<CompileDiagnostic>();
            foreach (var unit in units)
            {
                try
                {
                    diagnostics.AddRange(DbChronicleMigrator.CompileUnit(_config, units, unit).Diagnostics);
                }
                catch (Exception ex)
                {
                    diagnostics.Add(new CompileDiagnostic
                    {
                        Code = "E043",
                        Severity = DiagnosticSeverity.Error,
                        ChangeId = unit.Id,
                        Message = "编译异常：" + ex.Message
                    });
                }
            }

            diagnostics.AddRange(ChainValidator.Validate(units, _config));
            return diagnostics;
        }

        #endregion

        public IReadOnlyList<AppliedChange> Status()
        {
            return new VersionStore(_config).LoadAll();
        }

        public IReadOnlyList<ChangeUnit> PendingUnits()
        {
            var applied = new HashSet<string>(
                new VersionStore(_config).LoadAll()
                    .Where(x => !x.HasFailure)
                    .Select(x => x.ChangeId),
                StringComparer.OrdinalIgnoreCase);

            return LoadUnits().Where(x => !applied.Contains(x.Id)).ToList();
        }

        public void Dispose()
        {
            // 执行器由宿主创建与释放，这里不接管其生命周期

        }

        private static string ResolveConfigPath(string configPath)
        {
            if (string.IsNullOrEmpty(configPath))
            {
                return configPath;
            }

            return Path.IsPathRooted(configPath)
                ? configPath
                : DbChronicleUserDirectory.Resolve(configPath);
        }
    }
}
