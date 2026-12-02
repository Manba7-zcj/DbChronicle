using System.Collections.Generic;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Models.Operations;
using Xunit;

namespace DbChronicle.Tests
{
    public class MixedErrorRoundTests
    {
        private static List<CompileDiagnostic> Run(string dialect, string version, string sql)
        {
            var operation = new RawSqlOperation { Table = "t" };
            operation.SqlByDialect[dialect] = sql;
            var model = new DialectDdlModel(dialect, version);
            var sink = new List<CompileDiagnostic>();
            DialectDdlTracker.ApplyRawSql(model, operation, "mx", sink);
            return sink;
        }

        [Theory]
        [InlineData("mysql", "5.7", "CREATE TABLE dup_col_57 (id INT, id INT);", "dup-col")]
        [InlineData("mysql", "5.7", "CALL no_such_proc_57();", "call")]
        [InlineData("mysql", "5.7", "SELECT SUM(COUNT(*)) FROM t;", "nested-agg")]
        [InlineData("mysql", "8.0", "CREATE TABLE t_check_80 (id INT, CONSTRAINT ck CHECK (no_such_col > 0));", "check-ref")]
        [InlineData("mysql", "8.0", "SELECT * FROM JSON_TABLE('[1]', '$[*]');", "json-table")]
        [InlineData("mysql", "8.0", "SELECT GROUPING(id) FROM t;", "grouping")]
        [InlineData("postgresql", "18.0", "CREATE INDEX idx_am_18 ON t USING no_such_am (id);", "access-method")]
        [InlineData("postgresql", "18.0", "CREATE TABLE dup_col_18 (a INT, a TEXT);", "dup-col")]
        [InlineData("postgresql", "18.0", "SELECT DISTINCT ON (a) a, b FROM t ORDER BY b;", "distinct-on")]
        public void MixedErrors_ShouldWarn(string dialect, string version, string sql, string tag)
        {
            var sink = Run(dialect, version, sql);
            Assert.NotEmpty(sink);
            Assert.All(sink, x => Assert.Equal("W049", x.Code));
        }
    }
}