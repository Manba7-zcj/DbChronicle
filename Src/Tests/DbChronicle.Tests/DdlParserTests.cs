using System.Collections.Generic;
using System.Linq;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Models.Operations;
using Xunit;

namespace DbChronicle.Tests
{
    public class DdlParserTests
    {
        private static RawSqlOperation Raw(string dialect, string sql)
        {
            var operation = new RawSqlOperation { Table = "t" };
            operation.SqlByDialect[dialect] = sql;
            return operation;
        }

        private static DialectDdlModel Apply(string dialect, List<CompileDiagnostic> sink,
            params RawSqlOperation[] operations)
        {
            var model = new DialectDdlModel(dialect);
            foreach (var operation in operations)
            {
                DialectDdlTracker.ApplyRawSql(model, operation, "u1", sink);
            }
            return model;
        }

        private static TableDdlState State(DialectDdlModel model, string table)
        {
            TableDdlState state;
            model.TryGet(table, out state);
            return state;
        }

        [Fact]
        public void MySqlBaselineOptions_ShouldBeParsed()
        {
            var model = Apply("mysql", new List<CompileDiagnostic>(),
                Raw("mysql", "ALTER TABLE `t` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin ROW_FORMAT=Dynamic;"));

            var state = State(model, "t");
            Assert.NotNull(state);
            Assert.Equal("MyISAM", state.Engine);
            Assert.Equal("utf8", state.Charset);
            Assert.Equal("utf8_bin", state.Collation);
            Assert.Equal("Dynamic", state.RowFormat);
        }

        [Fact]
        public void StringLiteral_ShouldNeverBeMistakenForColumn()
        {
            var model = Apply("mysql", new List<CompileDiagnostic>(),
                Raw("mysql", "ALTER TABLE t CHANGE c1 c2 VARCHAR(20) DEFAULT 'ADD COLUMN x INT';"));

            var columns = State(model, "t").Columns;
            Assert.Contains("c2", columns);
            Assert.DoesNotContain("c1", columns);
            Assert.DoesNotContain("x", columns);
        }

        [Fact]
        public void MultiClauseAlter_ShouldTrackColumnsAndOptions()
        {
            var model = Apply("mysql", new List<CompileDiagnostic>(),
                Raw("mysql", "ALTER TABLE t ADD COLUMN a INT NULL, ADD COLUMN b VARCHAR(5) NOT NULL, ENGINE=InnoDB;"));

            var state = State(model, "t");
            Assert.Contains("a", state.Columns);
            Assert.Contains("b", state.Columns);
            Assert.Equal("InnoDB", state.Engine);
        }

        [Fact]
        public void PgSyntax_ShouldBeParsed()
        {
            var sink = new List<CompileDiagnostic>();
            var model = Apply("postgresql", sink,
                Raw("postgresql", "ALTER TABLE t ALTER COLUMN c TYPE varchar(10);"),
                Raw("postgresql", "ALTER TABLE t ADD COLUMN flag boolean DEFAULT false;"));

            Assert.DoesNotContain(sink, x => x.Code == "W047");
            Assert.Contains("flag", State(model, "t").Columns);
        }

        [Fact]
        public void CreateTable_ShouldExtractColumnsAndOptions()
        {
            var model = Apply("mysql", new List<CompileDiagnostic>(),
                Raw("mysql", "CREATE TABLE t (id INT PRIMARY KEY, name VARCHAR(10) NOT NULL, "
                    + "CONSTRAINT pk PRIMARY KEY (id), UNIQUE KEY uk (name), price DECIMAL(10,2)) "
                    + "ENGINE=MyISAM DEFAULT CHARSET=utf8;"));

            var state = State(model, "t");
            Assert.Equal(new[] { "id", "name", "price" }, state.Columns.OrderBy(x => x).ToArray());
            Assert.Equal("MyISAM", state.Engine);
            Assert.Equal("utf8", state.Charset);
        }

        [Fact]
        public void RenameTable_ShouldMoveState()
        {
            var model = Apply("mysql", new List<CompileDiagnostic>(),
                Raw("mysql", "ALTER TABLE `a` ENGINE=MyISAM;"),
                Raw("mysql", "RENAME TABLE a TO b;"));

            Assert.Null(State(model, "a"));
            var moved = State(model, "b");
            Assert.NotNull(moved);
            Assert.Equal("MyISAM", moved.Engine);
        }

        [Fact]
        public void UnresolvableStatements_ShouldWarn()
        {
            var sink = new List<CompileDiagnostic>();
            Apply("mysql", sink,
                Raw("mysql", "ALTER TABLE t FROBNICATE WIDGETS;"),
                Raw("mysql", "FOO BAR BAZ;"));

            Assert.Equal(2, sink.Count(x => x.Code == "W047"));
        }

        [Fact]
        public void DataStatementsAndComments_ShouldBeIgnored()
        {
            var sink = new List<CompileDiagnostic>();
            var model = Apply("mysql", sink,
                Raw("mysql", "SET @x = 'a;b';\n-- ALTER TABLE ghost DROP COLUMN y\nALTER TABLE t ENGINE=MyISAM;"));

            Assert.DoesNotContain(sink, x => x.Code == "W047");
            Assert.Equal("MyISAM", State(model, "t").Engine);
            Assert.DoesNotContain(State(model, "t").Columns, x => x == "y");
        }

        [Fact]
        public void DropTable_ShouldRemoveState()
        {
            var model = Apply("mysql", new List<CompileDiagnostic>(),
                Raw("mysql", "CREATE TABLE t (id INT);"),
                Raw("mysql", "DROP TABLE IF EXISTS t;"));

            Assert.Null(State(model, "t"));
        }
    }
}
