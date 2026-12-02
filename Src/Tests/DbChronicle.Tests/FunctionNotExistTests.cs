using System.Collections.Generic;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Models.Operations;
using Xunit;

namespace DbChronicle.Tests
{
    public class FunctionNotExistTests
    {
        private static List<CompileDiagnostic> Run(string dialect, string version, string sql)
        {
            var operation = new RawSqlOperation { Table = "t" };
            operation.SqlByDialect[dialect] = sql;
            var model = new DialectDdlModel(dialect, version);
            var sink = new List<CompileDiagnostic>();
            DialectDdlTracker.ApplyRawSql(model, operation, "fn", sink);
            return sink;
        }

        [Theory]
        [InlineData("mysql", "5.7", "SELECT CONCAT_57('a', 'b');")]
        [InlineData("mysql", "5.7", "SELECT UPPER_57('abc');")]
        [InlineData("mysql", "5.7", "SELECT LENGTH_57('abc');")]
        [InlineData("mysql", "8.0", "SELECT CONCAT_80('a', 'b');")]
        [InlineData("mysql", "8.0", "SELECT UPPER_80('abc');")]
        [InlineData("mysql", "8.0", "SELECT LENGTH_80('abc');")]
        [InlineData("postgresql", "18.0", "SELECT CONCAT_18('a', 'b');")]
        [InlineData("postgresql", "18.0", "SELECT UPPER_18('abc');")]
        [InlineData("postgresql", "18.0", "SELECT LENGTH_18('abc');")]
        public void UnknownFunctions_ShouldWarn(string dialect, string version, string sql)
        {
            var sink = Run(dialect, version, sql);
            Assert.NotEmpty(sink);
            Assert.All(sink, x => Assert.Equal("W049", x.Code));
        }

        [Theory]
        [InlineData("mysql", "8.0", "SELECT CONCAT(a, UPPER(name)) FROM users;")]
        [InlineData("postgresql", "18.0", "SELECT string_agg(name, chr(44)) FROM users;")]
        [InlineData("mysql", "8.0", "CREATE FUNCTION fn_rank(x INT) RETURNS INT DETERMINISTIC RETURN x;")]
        [InlineData("mysql", "8.0", "CREATE FUNCTION fn_rank(x INT) RETURNS INT RETURN x; SELECT fn_rank(1);")]
        public void KnownOrDefinedFunctions_ShouldNotWarn(string dialect, string version, string sql)
        {
            Assert.Empty(Run(dialect, version, sql));
        }
    }
}