using Xunit;

namespace DbChronicle.Tests
{
    public class AutoIncrementSeedTests
    {
        private const string SeedBody = "  <autoIncrementSeed table=\"t1\" column=\"id\" seed=\"10\"/>";

        [Fact]
        public void MySql_ShouldEmitAlterTableAutoIncrement()
        {
            var result = TestSupport.CompileWith("mysql", TestSupport.ParseSingle(SeedBody, false), false, null);

            Assert.Contains("ALTER TABLE `t1` AUTO_INCREMENT = 10;", result.Sql);
            Assert.False(result.HasErrors);
        }

        [Fact]
        public void MariaDb_ShouldEmitAlterTableAutoIncrement()
        {
            var result = TestSupport.CompileWith("mariadb", TestSupport.ParseSingle(SeedBody, false), false, null);

            Assert.Contains("ALTER TABLE `t1` AUTO_INCREMENT = 10;", result.Sql);
            Assert.False(result.HasErrors);
        }

        [Fact]
        public void PostgreSql_ShouldRestartIdentity()
        {
            var result = TestSupport.CompileWith("postgresql", TestSupport.ParseSingle(SeedBody, false), false, null);

            Assert.Contains("ALTER TABLE \"t1\" ALTER COLUMN \"id\" RESTART WITH 10;", result.Sql);
            Assert.False(result.HasErrors);
        }

        [Fact]
        public void PostgreSql_ShouldFail_WhenColumnMissing()
        {
            var unit = TestSupport.ParseSingle("  <autoIncrementSeed table=\"t1\" seed=\"10\"/>", false);
            var result = TestSupport.CompileWith("postgresql", unit, false, null);

            Assert.True(result.HasErrors);
            Assert.Contains("column", result.Sql + string.Join("", result.Diagnostics));
        }

        [Fact]
        public void SqlServer_ShouldReseedIdentity()
        {
            var result = TestSupport.CompileWith("sqlserver", TestSupport.ParseSingle(SeedBody, false), false, null);

            Assert.Contains("DBCC CHECKIDENT ('t1', RESEED, 10);", result.Sql);
            Assert.False(result.HasErrors);
        }

        [Fact]
        public void Sqlite_ShouldSilentlySkip()
        {
            var result = TestSupport.CompileWith("sqlite", TestSupport.ParseSingle(SeedBody, false), false, null);

            Assert.DoesNotContain("AUTO_INCREMENT", result.Sql);
            Assert.DoesNotContain("CHECKIDENT", result.Sql);
            Assert.DoesNotContain("RESTART", result.Sql);
            Assert.False(result.HasErrors);
        }

        [Fact]
        public void Parser_ShouldRejectInvalidSeed()
        {
            var unit = TestSupport.ParseSingle("  <autoIncrementSeed table=\"t1\" seed=\"abc\"/>", false);

            Assert.True(TestSupport.HasError(unit));
            Assert.Contains(unit.Diagnostics, x => x.Code == "E061");
        }

        [Fact]
        public void Parser_ShouldRejectMissingTable()
        {
            var unit = TestSupport.ParseSingle("  <autoIncrementSeed seed=\"10\"/>", false);

            Assert.True(TestSupport.HasError(unit));
            Assert.Contains(unit.Diagnostics, x => x.Code == "E061");
        }
    }
}
