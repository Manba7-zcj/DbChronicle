using System.Collections.Generic;
using System;

using DbChronicle.Configuration;
using DbChronicle.Execution;
using DbChronicle.Migrations.Executor;
using DbChronicle.Models;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Tests
{
    public class PreflightTests
    {
        private static DbChronicleConfig CreateConfig(string directory)
        {
            var config = TestSupport.CreateConfig(false);
            config.Paths.Migrations = directory;
            return config;
        }

        private static IReadOnlyList<ChangeUnit> CreateUnits(string directory)
        {
            TestSupport.WriteUnit(directory, "0000000000_baseline",
                "  <table name=\"nor_user\" action=\"CREATE\">\n"
                + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" autoIncrement=\"true\" nullable=\"false\"/>\n"
                + "  </table>");
            TestSupport.WriteUnit(directory, "20261102_100000_abcdef",
                "  <table name=\"nor_user\" action=\"ALTER\">\n"
                + "    <column name=\"name\" action=\"ADD\" type=\"String\" length=\"32\" nullable=\"true\"/>\n"
                + "  </table>");
            return new ChangeUnitLoader(CreateConfig(directory)).LoadAll();
        }

        [Fact]
        public void Validate_ShouldExecuteSeedAndPendingStatements()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var config = CreateConfig(directory);
            var units = CreateUnits(directory);
            var executor = new RecordingExecutor();

            var result = PreflightService.Validate(config, units, "0000000000", executor);

            Assert.True(result.Success);
            Assert.True(result.SeedUnits >= 1);
            Assert.Equal(1, result.PendingUnits);
            Assert.True(result.ExecutedStatements > 0);
            Assert.Equal(result.ExecutedStatements, executor.Executed.Count);
        }

        [Fact]
        public void Validate_ShouldSkipReplay_WhenNoPendingUnits()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var config = CreateConfig(directory);
            var units = CreateUnits(directory);
            var executor = new RecordingExecutor();

            var result = PreflightService.Validate(config, units, "2026110210", executor);

            Assert.True(result.Success);
            Assert.Equal(0, result.PendingUnits);
            Assert.Equal(0, result.ExecutedStatements);
            Assert.Empty(executor.Executed);
        }

        [Fact]
        public void Validate_ShouldReplayAllUnits_WhenBaseVersionEmpty()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var config = CreateConfig(directory);
            var units = CreateUnits(directory);
            var executor = new RecordingExecutor();

            var result = PreflightService.Validate(config, units, null, executor);

            Assert.True(result.Success);
            Assert.True(result.PendingUnits >= 1);
            Assert.True(result.ExecutedStatements > 0);
            Assert.Equal(result.ExecutedStatements, executor.Executed.Count);
        }

        [Fact]
        public void Validate_ShouldSkipSqlReplay_WhenNoBaseline()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var config = CreateConfig(directory);
            TestSupport.WriteUnit(directory, "20261102_100000_no_base",
                "  <table name=\"nor_user\" action=\"CREATE\">\n"
                + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/>\n"
                + "  </table>");
            var units = new ChangeUnitLoader(config).LoadAll();
            var executor = new RecordingExecutor();

            var result = PreflightService.Validate(config, units, null, executor);

            Assert.True(result.Success);
            Assert.Equal(0, result.SeedUnits);
            Assert.Equal(0, result.ExecutedStatements);
            Assert.Empty(executor.Executed);
        }

        [Fact]
        public void Validate_ShouldThrowStatementExecutionException_WithUnitAndSql()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var config = CreateConfig(directory);
            var units = CreateUnits(directory);

            var ex = Assert.Throws<StatementExecutionException>(() =>
                PreflightService.Validate(config, units, "0000000000", new FailingExecutor()));

            Assert.Equal("boom", ex.InnerException.Message);
            Assert.False(string.IsNullOrEmpty(ex.Sql));
            Assert.Contains("语句失败", ex.Describe());
        }

        [Fact]
        public void Validate_ShouldRejectDialectMismatch()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var config = CreateConfig(directory);
            var units = CreateUnits(directory);
            var executor = new RecordingExecutor { ExecutorDialect = "postgresql" };

            Assert.Throws<MigrationEnvironmentException>(() =>
                PreflightService.Validate(config, units, "0000000000", executor));
        }

        private sealed class RecordingExecutor : IDbExecutor
        {
            public List<string> Executed { get; } = new List<string>();

            public string ExecutorDialect { get; set; } = "mysql";

            public string DialectName
            {
                get { return ExecutorDialect; }
            }

            public bool SupportsTransactionalDdl
            {
                get { return false; }
            }

            public void Execute(string sql)
            {
                Executed.Add(sql);
            }

            public object Scalar(string sql)
            {
                return null;
            }

            public List<Dictionary<string, object>> Query(string sql)
            {
                return new List<Dictionary<string, object>>();
            }

            public void BeginTransaction()
            {
            }

            public void Commit()
            {
            }

            public void Rollback()
            {
            }

            public void Dispose()
            {
            }
        }

        private sealed class FailingExecutor : IDbExecutor
        {
            public string DialectName
            {
                get { return "mysql"; }
            }

            public bool SupportsTransactionalDdl
            {
                get { return false; }
            }

            public void Execute(string sql)
            {
                throw new InvalidOperationException("boom");
            }

            public object Scalar(string sql)
            {
                return null;
            }

            public List<Dictionary<string, object>> Query(string sql)
            {
                return new List<Dictionary<string, object>>();
            }

            public void BeginTransaction()
            {
            }

            public void Commit()
            {
            }

            public void Rollback()
            {
            }

            public void Dispose()
            {
            }
        }
    }
}
