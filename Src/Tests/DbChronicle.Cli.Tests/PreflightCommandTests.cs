using System.IO;
using System;
using System.Linq;

using DbChronicle.Cli;
using DbChronicle.Configuration;
using DbChronicle.Migrations.Executor;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Cli.Tests
{
    public class PreflightCommandTests
    {
        [Fact]
        public void Preflight_ShouldRejectInvalidSince()
        {
            var directory = Path.Combine(Path.GetTempPath(), "dbchronicle-cli-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var args = CliArguments.Parse(new[]
            {
                "--no-config", "--migrations", directory, "--dialect", "mysql", "--since", "202611"
            });

            var ex = Assert.Throws<CliFailureException>(() => Commands.Preflight(args));

            Assert.Contains("yyyyMMddHH", ex.Message);
        }

        [Fact]
        public void BuildSeedSql_ShouldSkipHistoryBeforeBaseline()
        {
            var directory = Path.Combine(Path.GetTempPath(), "dbchronicle-cli-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var enc = new System.Text.UTF8Encoding(false);
            var baseline = "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<changeUnit id=\"2026070100_baseline\" curVersion=\"2026070100\">"
                + "<rawSql name=\"t\"><sql dialect=\"postgresql\">CREATE TABLE t (id bigint);</sql></rawSql>"
                + "</changeUnit>";
            var legacy = "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<changeUnit id=\"2019051600\" curVersion=\"2019051600\">"
                + "<table name=\"t\" action=\"ALTER\"><column name=\"id\" action=\"MODIFY\" type=\"Int32\" autoIncrement=\"true\" nullable=\"false\"/></table>"
                + "</changeUnit>";
            var pending = "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<changeUnit id=\"2026110214\" curVersion=\"2026110214\">"
                + "<table name=\"t\" action=\"ALTER\"><column name=\"extra\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/></table>"
                + "</changeUnit>";
            File.WriteAllText(Path.Combine(directory, "2026070100_baseline.xml"), baseline, enc);
            File.WriteAllText(Path.Combine(directory, "2019051600.xml"), legacy, enc);
            File.WriteAllText(Path.Combine(directory, "2026110214.xml"), pending, enc);

            var config = new DbChronicleConfig { BaseDirectory = directory };
            config.Database.Dialect = "postgresql";
            config.Paths.Migrations = directory;
            var units = new ChangeUnitLoader(config).LoadAll();

            var statements = PreflightService.BuildSeedSql(config, units, "2026070100");

            Assert.Single(statements);
            Assert.DoesNotContain(statements, x => x.Contains("MODIFY"));
            Assert.DoesNotContain(statements, x => x.Contains("extra"));
        }

        [Fact]
        public void BuildSeedSql_ShouldReturnEmpty_WhenNoBaseline()
        {
            var directory = Path.Combine(Path.GetTempPath(), "dbchronicle-cli-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var enc = new System.Text.UTF8Encoding(false);
            File.WriteAllText(Path.Combine(directory, "2026110214.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<changeUnit id=\"2026110214\" curVersion=\"2026110214\">"
                + "<table name=\"t\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>"
                + "</changeUnit>", enc);

            var config = new DbChronicleConfig { BaseDirectory = directory };
            config.Database.Dialect = "postgresql";
            config.Paths.Migrations = directory;
            var units = new ChangeUnitLoader(config).LoadAll();

            var statements = PreflightService.BuildSeedSql(config, units, "2026111209");

            Assert.Empty(statements);
        }

        [Fact]
        public void Preflight_ShouldRejectUnsafeTempDatabaseName()
        {
            var directory = Path.Combine(Path.GetTempPath(), "dbchronicle-cli-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var args = CliArguments.Parse(new[]
            {
                "--no-config", "--migrations", directory, "--dialect", "mysql",
                "--since", "2026110200", "--temp-database", "bad-name;"
            });

            var ex = Assert.Throws<CliFailureException>(() => Commands.Preflight(args));

            Assert.Contains("temp-database", ex.Message);
        }
    }
}
