using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;

using DbChronicle.Configuration;
using DbChronicle.Diagnostics;
using DbChronicle.Execution;
using DbChronicle.Migrations.Executor;
using DbChronicle.Models;
using DbChronicle.Parsing;

namespace DbChronicle.Cli
{
    public static partial class Commands
    {
        public static int Preflight(CliArguments args)
        {
            var config = LoadConfig(args);
            var dialect = config.Database.Dialect;
            var units = new ChangeUnitLoader(config).LoadAll();
            var since = args.Get("since", null);
            if (!string.IsNullOrEmpty(since) && (since.Length != 10 || !since.All(char.IsDigit)))
            {
                throw new CliFailureException(ExitCodes.Usage, "--since 必须为 yyyyMMddHH");
            }

            var tempName = args.Get("temp-database", "dbchronicle_preflight");
            if (tempName.Any(x => !char.IsLetterOrDigit(x) && x != '_'))
            {
                throw new CliFailureException(ExitCodes.Usage, "--temp-database 只允许字母、数字与下划线");
            }

            var host = args.Get("host", null);
            var port = args.Get("port", null);
            var user = args.Get("user", null);
            var password = Environment.GetEnvironmentVariable("DBCHRONICLE_DB_PASSWORD");
            var seedOnly = string.IsNullOrEmpty(host) && string.IsNullOrEmpty(port)
                && string.IsNullOrEmpty(user) && string.IsNullOrEmpty(password);
            if (seedOnly)
            {
                return WriteSeedSql(config, units, since);
            }

            if (string.IsNullOrEmpty(password))
            {
                throw new CliFailureException(ExitCodes.Environment, "未设置 DBCHRONICLE_DB_PASSWORD 环境变量");
            }

            var factory = Host.ResolveExecutor(dialect);
            if (string.Equals(Normalize(dialect), "sqlite", StringComparison.OrdinalIgnoreCase))
            {
                return PreflightSqlite(config, units, since, factory, tempName);
            }

            if (string.IsNullOrEmpty(host))
            {
                host = "localhost";
            }
            if (string.IsNullOrEmpty(port))
            {
                port = DefaultPortOf(dialect);
            }
            if (string.IsNullOrEmpty(user))
            {
                user = DefaultUserOf(dialect);
            }

            var adminDatabase = AdminDatabaseOf(dialect);
            var adminConnection = BuildConnectionString(dialect, host, port, user, password, adminDatabase);
            var tempConnection = BuildConnectionString(dialect, host, port, user, password, tempName);

            try
            {
                ExecuteDatabaseOperation(factory, adminConnection, dialect, false, tempName);
                ExecuteDatabaseOperation(factory, adminConnection, dialect, true, tempName);
            }
            catch (Exception ex)
            {
                throw new CliFailureException(ExitCodes.Environment, "创建临时库失败：" + ex.Message);
            }

            try
            {
                using (var executor = factory.Create(tempConnection))
                {
                    var result = PreflightService.Validate(config, units, since, executor,
                        message => Console.Error.WriteLine(message));
                    Console.WriteLine("preflight ok: seed=" + result.SeedUnits + " pending=" + result.PendingUnits
                        + " statements=" + result.ExecutedStatements);
                }
                return ExitCodes.Success;
            }
            catch (StatementExecutionException ex)
            {
                Console.Error.WriteLine("error: " + ex.Describe());
                Console.Error.WriteLine("sql: " + ex.Sql);
                return ExitCodes.Execution;
            }
            catch (ChainValidationException ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                return ex.ExitCode;
            }
            catch (CompilationException ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                return ExitCodes.Usage;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                return ExitCodes.Execution;
            }
            finally
            {
                try
                {
                    ExecuteDatabaseOperation(factory, adminConnection, dialect, false, tempName);
                }
                catch
                {
                }
            }
        }

        private static int WriteSeedSql(DbChronicleConfig config, IReadOnlyList<ChangeUnit> units, string since)
        {
            var statements = PreflightService.BuildSeedSql(config, units, since);
            var count = 0;
            foreach (var statement in statements)
            {
                var line = FlattenStatement(statement);
                if (line.Length > 0)
                {
                    Console.WriteLine(line);
                    count++;
                }
            }
            Console.Error.WriteLine("seed-sql statements=" + count);
            return ExitCodes.Success;
        }

        private static int PreflightSqlite(DbChronicleConfig config, IReadOnlyList<ChangeUnit> units,
            string since, IDbExecutorFactory factory, string tempName)
        {
            var path = Path.GetFullPath(tempName);
            try
            {
                using (var executor = factory.Create("Data Source=" + path + ";Mode=ReadWriteCreate"))
                {
                    var result = PreflightService.Validate(config, units, since, executor,
                        message => Console.Error.WriteLine(message));
                    Console.WriteLine("preflight ok: seed=" + result.SeedUnits + " pending=" + result.PendingUnits
                        + " statements=" + result.ExecutedStatements);
                }
                return ExitCodes.Success;
            }
            catch (StatementExecutionException ex)
            {
                Console.Error.WriteLine("error: " + ex.Describe());
                Console.Error.WriteLine("sql: " + ex.Sql);
                return ExitCodes.Execution;
            }
            finally
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                }
            }
        }

        private static void ExecuteDatabaseOperation(IDbExecutorFactory factory, string connectionString,
            string dialect, bool create, string database)
        {
            using (var executor = factory.Create(connectionString))
            {
                var name = QuoteIdentifier(dialect, database);
                if (create)
                {
                    executor.Execute("CREATE DATABASE " + name);
                }
                else if (string.Equals(Normalize(dialect), "sqlserver", StringComparison.OrdinalIgnoreCase))
                {
                    executor.Execute("IF DB_ID('" + database + "') IS NOT NULL DROP DATABASE " + name);
                }
                else
                {
                    executor.Execute("DROP DATABASE IF EXISTS " + name);
                }
            }
        }

        private static string QuoteIdentifier(string dialect, string name)
        {
            var normalized = Normalize(dialect);
            if (normalized == "postgresql")
            {
                return "\"" + name + "\"";
            }
            if (normalized == "mysql" || normalized == "mariadb")
            {
                return "`" + name + "`";
            }
            return "[" + name + "]";
        }

        private static string AdminDatabaseOf(string dialect)
        {
            var normalized = Normalize(dialect);
            if (normalized == "postgresql")
            {
                return "postgres";
            }
            if (normalized == "sqlserver")
            {
                return "master";
            }
            return "mysql";
        }

        private static string DefaultPortOf(string dialect)
        {
            var normalized = Normalize(dialect);
            if (normalized == "postgresql")
            {
                return "5432";
            }
            if (normalized == "sqlserver")
            {
                return "1433";
            }
            return "3306";
        }

        private static string DefaultUserOf(string dialect)
        {
            var normalized = Normalize(dialect);
            if (normalized == "postgresql")
            {
                return "postgres";
            }
            if (normalized == "sqlserver")
            {
                return "sa";
            }
            return "root";
        }

        private static string BuildConnectionString(string dialect, string host, string port,
            string user, string password, string database)
        {
            var normalized = Normalize(dialect);
            if (normalized == "postgresql")
            {
                return "Host=" + host + ";Port=" + port + ";Database=" + database + ";Username=" + user
                    + ";Password=" + password + ";Timeout=30;Command Timeout=0";
            }
            if (normalized == "sqlserver")
            {
                return "Data Source=" + host + "," + port + ";Initial Catalog=" + database + ";User ID=" + user
                    + ";Password=" + password + ";TrustServerCertificate=true;Encrypt=false";
            }
            return "Server=" + host + ";Port=" + port + ";Database=" + database + ";User ID=" + user
                + ";Password=" + password + ";DefaultCommandTimeout=0;Allow User Variables=true";
        }

        private static string Normalize(string dialect)
        {
            var name = (dialect ?? "").Trim().ToLowerInvariant();
            if (name == "pg" || name == "pgsql")
            {
                return "postgresql";
            }
            return name;
        }
    }
}
