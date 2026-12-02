using System.Collections.Generic;
using System.Linq;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Models.Operations;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Tests
{
    public class SeedIterationE2ETests
    {
        private static List<ChangeUnit> ParseUnits(params string[] bodies)
        {
            var ids = new[]
            {
                "0000000000_baseline",
                "20261202_100000_a1",
                "20261202_110000_a2"
            };
            var directory = TestSupport.CreateMigrationsDirectory();
            var parser = new ChangeUnitParser(TestSupport.CreateConfig(false));
            var units = new List<ChangeUnit>();
            for (var i = 0; i < bodies.Length; i++)
            {
                units.Add(parser.Parse(TestSupport.WriteUnit(directory, ids[i], bodies[i])));
            }
            return units;
        }

        private const string SeedBody =
            "  <table name=\"orders\" action=\"CREATE\">\n"
            + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" nullable=\"false\" primaryKey=\"true\"/>\n"
            + "    <column name=\"amount\" action=\"ADD\" type=\"Decimal\" precision=\"12\" scale=\"2\" nullable=\"false\" defaultValue=\"0\"/>\n"
            + "  </table>\n"
            + "  <table name=\"customers\" action=\"CREATE\">\n"
            + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" nullable=\"false\" primaryKey=\"true\"/>\n"
            + "  </table>\n"
            + "  <rawSql name=\"orders\">\n"
            + "    <sql dialect=\"mysql\">ALTER TABLE `orders` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin;</sql>\n"
            + "  </rawSql>\n"
            + "  <procedure name=\"fn_ok\">\n"
            + "    <sql dialect=\"mysql\">CREATE FUNCTION fn_ok(x INT) RETURNS INT DETERMINISTIC RETURN x;</sql>\n"
            + "  </procedure>";

        private const string ChangeBody =
            "  <table name=\"orders\" action=\"ALTER\">\n"
            + "    <column name=\"note\" action=\"ADD\" type=\"String\" length=\"50\" nullable=\"true\"/>\n"
            + "    <foreignKey action=\"ADD\" name=\"fk_orders_customer\" columns=\"id\" refTable=\"customers\" refColumns=\"id\"/>\n"
            + "  </table>\n"
            + "  <rawSql name=\"orders\">\n"
            + "    <sql dialect=\"mysql\">ALTER TABLE `orders` ADD COLUMN ext VARCHAR(20) NULL;</sql>\n"
            + "  </rawSql>\n"
            + "  <rawSql name=\"call_ok\">\n"
            + "    <sql dialect=\"mysql\">CALL fn_ok(1);</sql>\n"
            + "  </rawSql>\n"
            + "  <rawSql name=\"call_bad\">\n"
            + "    <sql dialect=\"mysql\">CALL no_such_proc(1);</sql>\n"
            + "  </rawSql>";

        [Fact]
        public void SeedAndChangeUnits_IterateDdlState_EndToEnd()
        {
            var units = ParseUnits(SeedBody, ChangeBody);
            var diagnostics = new ChangeChecker().Check(units, null, "mysql", "8.0");

            var codes = diagnostics.Select(x => x.Code).ToList();
            Assert.DoesNotContain(codes, x => x != null && x.StartsWith("E"));

            Assert.Contains("W048", codes);

            var w049 = diagnostics.Where(x => x.Code == "W049").ToList();
            Assert.Contains(w049, x => x.Message.Contains("no_such_proc"));
            Assert.DoesNotContain(w049, x => x.Message.Contains("fn_ok"));
        }

        [Fact]
        public void SeedRawSql_InitializesState_ChangeRawSql_Iterates()
        {
            var model = new DialectDdlModel("mysql", "8.0");
            var seedOp = new RawSqlOperation { Table = "orders" };
            seedOp.SqlByDialect["mysql"] = "ALTER TABLE `orders` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin;";
            var fnOp = new RawSqlOperation { Table = "fn_ok" };
            fnOp.SqlByDialect["mysql"] = "CREATE FUNCTION fn_ok(x INT) RETURNS INT DETERMINISTIC RETURN x;";
            var sink = new List<CompileDiagnostic>();
            DialectDdlTracker.ApplyRawSql(model, seedOp, "seed", sink);
            DialectDdlTracker.ApplyRawSql(model, fnOp, "seed", sink);

            TableDdlState state;
            Assert.True(model.TryGet("orders", out state));
            Assert.Equal("MyISAM", state.Engine);
            Assert.Equal("utf8", state.Charset);
            Assert.Equal("utf8_bin", state.Collation);
            Assert.True(model.HasRoutine("fn_ok"));

            var changeOp = new RawSqlOperation { Table = "orders" };
            changeOp.SqlByDialect["mysql"] = "ALTER TABLE `orders` ADD COLUMN ext VARCHAR(20) NULL;";
            DialectDdlTracker.ApplyRawSql(model, changeOp, "change", sink);

            Assert.Contains("ext", state.Columns);
        }
    }
}