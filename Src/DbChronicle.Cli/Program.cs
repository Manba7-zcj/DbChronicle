using System;
using System.Collections.Generic;
using System.Text;

using DbChronicle.Cli.Plugins;
using DbChronicle.Cli.Plugins.Loading;

namespace DbChronicle.Cli
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = System.Text.Encoding.UTF8;
            }
            catch
            {
            }

            if (args.Length == 0 || args[0] == "--help" || args[0] == "-h")
            {
                PrintUsage();
                return args.Length == 0 ? ExitCodes.Usage : ExitCodes.Success;
            }

            var command = args[0].ToLowerInvariant();
            var arguments = CliArguments.Parse(Slice(args, 1));
            WarnUnknownOptions(command, arguments);

            // 插件宿主：启动时只定位目录，不加载任何插件 dll（真正需要能力时才加载）
            using (var plugins = new PluginHost(arguments.Get("plugin-dir", null), arguments.Has("unload-plugins")))
            {
                Commands.Plugins = plugins;

                try
                {
                    switch (command)
                    {
                        case "init":
                            return Commands.Init(arguments);
                        case "new":
                            return Commands.New(arguments);
                        case "compile":
                            return Commands.Compile(arguments);
                        case "check":
                            return Commands.Check(arguments);
                        case "preflight":
                            return Commands.Preflight(arguments);
                        case "upgrade":
                        case "apply":
                            return Commands.Apply(arguments);
                        case "status":
                            return Commands.Status(arguments);
                        case "verify":
                        case "verify-checksum":
                            return Commands.Verify(arguments);
                        case "scan":
                            return Commands.Scan(arguments);
                        case "scan-db":
                            return Commands.ScanDatabase(arguments);
                        case "codegen":
                            return Commands.GenerateCode(arguments);
                        case "rollback":
                            return Commands.Rollback(arguments);
                        case "release":
                            return Commands.Release(arguments);
                        case "plugin":
                            return Commands.Plugin(arguments);
                        default:
                            // 插件可注册新命令（ICommandContext → 退出码）；内建命令优先
                            var pluginCommand = ResolvePluginCommand(plugins, command);
                            if (pluginCommand != null)
                            {
                                return pluginCommand.Handler(new PluginCommandContext(arguments));
                            }

                            Console.Error.WriteLine("未知命令：" + command);
                            PrintUsage();
                            return ExitCodes.Usage;
                    }
                }
                catch (PluginNotInstalledException ex)
                {
                    Console.Error.WriteLine("error: " + ex.Message);
                    return ExitCodes.MissingPlugin;
                }
                catch (CliFailureException ex)
                {
                    Console.Error.WriteLine("error: " + ex.Message);
                    return ex.ExitCode;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("error: " + ex.Message);
                    return ExitCodes.Execution;
                }
            }
        }

        /// <summary>查找插件注册的命令；插件加载失败时退回"未知命令"而不中断。</summary>
        private static DbChronicle.Cli.Plugins.PluginCommand ResolvePluginCommand(PluginHost plugins, string name)
        {
            try
            {
                return plugins.Commands.TryGetValue(name, out var command) ? command : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static readonly Dictionary<string, string[]> KnownOptions =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "init", new[] { "dialect", "db-version", "version" } },
                { "new", new[] { "description", "desc", "curVersion", "preVersion", "author" } },
                { "compile", new[] { "output-dir", "out", "split", "all-dialects", "change-id", "pending", "emit", "pipe", "since" } },
                { "check", new[] { "strict-warnings", "since" } },
                { "preflight", new[] { "since", "host", "port", "user", "temp-database" } },
                { "upgrade", new[] { "dry-run", "mark-applied", "restart", "continue-on-error", "check-drift", "backfill-logs" } },
                { "apply", new[] { "dry-run", "mark-applied", "restart", "continue-on-error", "check-drift", "backfill-logs" } },
                { "status", new[] { "release" } },
                { "verify", new string[0] },
                { "verify-checksum", new string[0] },
                { "scan", new[] { "from", "assembly", "source", "language", "lang", "output-file", "out",
                    "include-tables", "tables", "exclude-tables", "exclude",
                    "no-indexes", "no-foreign-keys", "no-check-constraints", "no-comments" } },
                { "scan-db", new[] { "output-file", "out",
                    "include-tables", "tables", "exclude-tables", "exclude",
                    "no-indexes", "no-foreign-keys", "no-check-constraints", "no-comments" } },
                { "codegen", new[] { "language", "lang", "output-dir", "out", "namespace", "no-comments", "no-column-mapping" } },
                { "rollback", new[] { "target-release", "to-release", "apply" } },
                { "release", new[] { "freeze", "sealed-by" } },
                { "plugin", new string[0] }
            };

        private static readonly string[] GlobalOptions = { "config", "no-config", "plugin-dir", "unload-plugins",
            "dialect", "db-version", "environment", "migrations", "version-log",
            "baseline", "baseline-frozen", "no-baseline-frozen", "baseline-frozen-at",
            "quote-identifiers", "no-quote-identifiers", "sql-comments", "no-sql-comments",
            "include-rollback", "no-include-rollback",
            "incremental-modify", "no-incremental-modify", "statement-delimiter",
            "strict-reference-check", "no-strict-reference-check",
            "accept-late-submission", "releases", "capability-level", "version-drift-policy",
            "lock-timeout", "commit-scope", "commit-batch-size" };

        private static void WarnUnknownOptions(string command, CliArguments arguments)
        {
            string[] known;
            if (!KnownOptions.TryGetValue(command, out known))
            {
                return;
            }

            foreach (var name in arguments.Names)
            {
                var key = name.ToLowerInvariant();
                if (Array.IndexOf(GlobalOptions, key) >= 0 || Array.IndexOf(known, key) >= 0)
                {
                    continue;
                }

                Console.Error.WriteLine("warning: 未知参数 --" + name + "（" + command + " 支持："
                    + DescribeOptions(known) + "；全局：--config / --plugin-dir / --unload-plugins）");
            }
        }

        private static string DescribeOptions(string[] names)
        {
            if (names.Length == 0)
            {
                return "（无命令参数）";
            }

            var builder = new StringBuilder();
            foreach (var name in names)
            {
                if (builder.Length > 0)
                {
                    builder.Append(" / ");
                }
                builder.Append("--").Append(name);
            }
            return builder.ToString();
        }

        private static string[] Slice(string[] args, int start)
        {
            var result = new string[Math.Max(0, args.Length - start)];
            Array.Copy(args, start, result, 0, result.Length);
            return result;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("db-chronicle —— 数据库版本托管与升级工具集");
            Console.WriteLine();
            Console.WriteLine("用法：db-chronicle <command> [options]");
            Console.WriteLine();
            Console.WriteLine("  init                  生成默认配置与目录");
            Console.WriteLine("                        （--dialect <mysql|mariadb|postgresql|sqlserver|sqlite> / --db-version <version>）");
            Console.WriteLine("  new --description <text>");
            Console.WriteLine("                        生成变更单元（可选 --release / --author）");
            Console.WriteLine("  compile               编译为 SQL（不连数据库，--output-dir <dir> / --split / --all-dialects）");
            Console.WriteLine("                        --since <version> 只编译版本之后的单元（8 位日期按当天 000000 处理）");
            Console.WriteLine("                        --emit pipe 不写任何文件，把结果按分隔符文本记录写到 stdout");
            Console.WriteLine("                        --pipe <name> 同上，但写到命名管道 \\\\.\\pipe\\<name>（仅 Windows）");
            Console.WriteLine("  check                 检测语义冲突（不连数据库，--strict-warnings）");
            Console.WriteLine("  preflight             传连接信息时在临时库重演；不传时只输出种子迭代库 SQL（逐行）");
            Console.WriteLine("                        （--since <yyyyMMddHH> / --host / --port / --user / --temp-database；");
            Console.WriteLine("                        密码读 DBCHRONICLE_DB_PASSWORD；无连接参数即 seed-sql 模式）");
            Console.WriteLine("  upgrade               执行待应用的变更单元，写入状态与审计（别名 apply）");
            Console.WriteLine("                        （--dry-run / --restart / --check-drift /");
            Console.WriteLine("                        --continue-on-error / --mark-applied <id> / --backfill-logs）");
            Console.WriteLine("  status                查看版本托管状态（读本地状态文件，--release <yyyyMMddHH>）");
            Console.WriteLine("  verify-checksum       校验已应用文件的 checksum（读本地状态文件；旧名 verify 仍兼容）");
            Console.WriteLine("  scan --from <kind>    反向生成基线草案（--output-file <file>）");
            Console.WriteLine("                        --from source   需 --source <dir>（--language csharp|java|go|typescript|auto）");
            Console.WriteLine("                        --from assembly 需 --assembly <dll>");
            Console.WriteLine("                        --from database 等同 scan-db（读现有库结构）");
            Console.WriteLine("                        不写 --from 时按 --assembly / --source 自动推断");
            Console.WriteLine("  scan-db               等价 scan --from database");
            Console.WriteLine("                        （--include-tables a,b / --exclude-tables c / --no-indexes 等开关）");
            Console.WriteLine("  codegen               由 migrations 生成实体代码（--language <lang> --output-dir <dir> --namespace <ns>）");
            Console.WriteLine("  rollback --target-release <yyyyMMddHH>  生成回滚 SQL（默认 dry-run，加 --apply 执行）");
            Console.WriteLine("  release --freeze <yyyyMMddHH>           生成不可变封版清单（releases/<release>.release.xml，可加 --sealed-by）");
            Console.WriteLine("  plugin list|disable|enable <name> 查看/启停已部署的插件（状态存用户目录，工具升级后仍有效）");
            Console.WriteLine();
            Console.WriteLine("通用选项：--config <path>（默认 DbchronicleConfig.xml，缺失时自动生成）");
            Console.WriteLine("          --no-config        完全不读也不生成配置文件（等价于旧 --migrations，推荐显式使用）");
            Console.WriteLine("          --migrations <dir> 变更单元目录（与 --no-config 同用时即零配置模式）");
            Console.WriteLine("          --dialect <name> / --db-version <ver>");
            Console.WriteLine("          （别名：postgres / pg / pgsql → postgresql；mssql → sqlserver）");
            Console.WriteLine("          --environment <name> / --version-log <dir> / --output-dir <dir>");
            Console.WriteLine("          --baseline <file> / --baseline-frozen / --no-baseline-frozen / --baseline-frozen-at <v>");
            Console.WriteLine("          --quote-identifiers / --no-quote-identifiers / --sql-comments / --no-sql-comments");
            Console.WriteLine("          --include-rollback / --no-include-rollback");
            Console.WriteLine("          --incremental-modify / --no-incremental-modify / --statement-delimiter <s>");
            Console.WriteLine("          --strict-reference-check / --no-strict-reference-check（引用存在性检查，默认开；零配置模式默认关）");
            Console.WriteLine("          --accept-late-submission（允许迟交：E121 降为 W046）");
            Console.WriteLine("          --releases <dir> 封版清单目录（默认 ./releases）");
            Console.WriteLine("          --capability-level <v> / --version-drift-policy <warn|strict>（跨数据库版本的能力级别检查）");
            Console.WriteLine("          --lock-timeout <sec> / --commit-scope <unit|table|batch> / --commit-batch-size <n>");
            Console.WriteLine("          以上参数与配置文件中的同名字段一一对应，全部可由命令行覆盖");
            Console.WriteLine("输出参数：--output-dir <dir> 指定输出目录；--output-file <file> 指定输出文件");
            Console.WriteLine("          （不传时用配置里的 paths.output；scan / scan-db / codegen 另有各自的默认值）");
            Console.WriteLine("          旧参数 --out 仍兼容，新脚本请用上面两个明确名字");
            Console.WriteLine("连接信息：环境变量 DBCHRONICLE_CONN，或交互式输入");
            Console.WriteLine();
            Console.WriteLine("插件：--plugin-dir <dir>（默认 <exe>/plugins，缺失时用 <exe> 目录）");
            Console.WriteLine("      --unload-plugins   命令结束后卸载已加载的插件");
            Console.WriteLine("      数据库执行（upgrade / scan --from database / rollback --apply）");
            Console.WriteLine("      与源码扫描（scan --from source|assembly）由插件提供");
            Console.WriteLine("      （DbChronicle.Executor.AdoNet / Scanner.Source / Scanner.Languages），");
            Console.WriteLine("      缺失时输出提示并返回退出码 6。compile / check / new / status / verify-checksum 不需要插件。");
            Console.WriteLine("插件命令：插件可通过 AddCommand 注册新命令（用 db-chronicle plugin list 查看已注册的命令）。");
        }
    }
}
