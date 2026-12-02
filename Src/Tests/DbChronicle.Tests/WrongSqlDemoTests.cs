using System.Collections.Generic;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Models.Operations;
using Xunit;
using Xunit.Abstractions;

namespace DbChronicle.Tests
{
    public class WrongSqlDemoTests
    {
        private readonly ITestOutputHelper _output;

        public WrongSqlDemoTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static List<CompileDiagnostic> Run(string dialect, string version, string sql)
        {
            var operation = new RawSqlOperation { Table = "users" };
            operation.SqlByDialect[dialect] = sql;
            var model = new DialectDdlModel(dialect, version);
            var sink = new List<CompileDiagnostic>();
            DialectDdlTracker.ApplyRawSql(model, operation, "demo", sink);
            return sink;
        }

        [Theory]
        [InlineData("mysql", "5.7", "SELECT id, name FORM users WHERE id = 1;", 0)]
        [InlineData("mysql", "5.7", "SELECT id, ROW_NUMBER() OVER (ORDER BY id) AS rn FROM users;", 1)]
        [InlineData("mysql", "5.7", "SELECT * FROM a FULL OUTER JOIN b ON a.id = b.id;", 1)]
        [InlineData("postgresql", "18.0", "SELECT * FROM users LIMIT 10, 20;", 1)]
        [InlineData("postgresql", "18.0", "SELECT `id` FROM users;", 1)]
        [InlineData("postgresql", "18.0", "SELECT id FROM users RETURNING *;", 1)]
        public void WrongSql_CheckResult(string dialect, string version, string sql, int expected)
        {
            var sink = Run(dialect, version, sql);
            Assert.Equal(expected, sink.Count);
            if (expected > 0)
            {
                Assert.All(sink, x => Assert.Equal("W049", x.Code));
            }
        }

        [Theory]
        [InlineData("mysql", "8.0", "SELECT id, ROW_NUMBER() OVER (ORDER BY id) AS rn FROM users;")]
        [InlineData("mysql", "5.7", "SELECT * FROM users LIMIT 20;")]
        [InlineData("postgresql", "18.0", "SELECT \"id\" FROM users;")]
        [InlineData("postgresql", "18.0", "SELECT * FROM users LIMIT 20 OFFSET 10;")]
        [InlineData("postgresql", "18.0", "SELECT * FROM a FULL OUTER JOIN b ON a.id = b.id;")]
        [InlineData("mysql", "5.7", "SELECT 1 /* FULL OUTER JOIN */ FROM t;")]
        public void ValidSql_ShouldNotWarn(string dialect, string version, string sql)
        {
            Assert.Empty(Run(dialect, version, sql));
        }

        [Fact]
        public void MySql_DoubleColonCast_ShouldWarn()
        {
            var sink = Run("mysql", "8.0", "SELECT id::text FROM t;");
            Assert.Single(sink);
            Assert.Equal("W049", sink[0].Code);
        }

        [Theory]
        [InlineData("mysql", "5.7", "WITH cte AS (SELECT 1 AS n) SELECT * FROM cte;")]
        [InlineData("mysql", "5.7", "SELECT 1 INTERSECT SELECT 2;")]
        [InlineData("mysql", "5.7", "SELECT STRING_AGG('a', ',');")]
        [InlineData("postgresql", "18.0", "CREATE TABLE t (id INT AUTO_INCREMENT PRIMARY KEY);")]
        [InlineData("postgresql", "18.0", "INSERT IGNORE INTO users(id) VALUES (1);")]
        [InlineData("postgresql", "18.0", "SELECT 1 / 0;")]
        public void WrongSql_Round2_ShouldWarn(string dialect, string version, string sql)
        {
            var sink = Run(dialect, version, sql);
            Assert.NotEmpty(sink);
            Assert.All(sink, x => Assert.Equal("W049", x.Code));
        }

        [Theory]
        [InlineData("mysql", "8.0", "WITH cte AS (SELECT 1 AS n) SELECT * FROM cte;")]
        [InlineData("mysql", "8.0.31", "SELECT 1 INTERSECT SELECT 2;")]
        [InlineData("mysql", "5.7", "SELECT GROUP_CONCAT(name) FROM t;")]
        [InlineData("postgresql", "18.0", "CREATE TABLE t (id INT GENERATED ALWAYS AS IDENTITY PRIMARY KEY);")]
        [InlineData("postgresql", "18.0", "INSERT INTO users(id) VALUES (1) ON CONFLICT DO NOTHING;")]
        [InlineData("postgresql", "18.0", "SELECT 1 / 2;")]
        [InlineData("mysql", "5.7", "SELECT note FROM t WHERE note = 'x / 0';")]
        public void ValidSql_Round2_ShouldNotWarn(string dialect, string version, string sql)
        {
            Assert.Empty(Run(dialect, version, sql));
        }
    }
}
