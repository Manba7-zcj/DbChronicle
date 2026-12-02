using System.Linq;

using DbChronicle.Common.Enums;
using DbChronicle.Models;
using Xunit;

namespace DbChronicle.Scanner.Tests
{
    public class BaselineDialectOptionsTests
    {
        private static ScanResult CreateResult()
        {
            var result = new ScanResult();

            var myisam = new ScannedTable
            {
                Name = "useraccess",
                Engine = "MyISAM",
                Charset = "utf8",
                Collation = "utf8_bin",
                RowFormat = "DYNAMIC"
            };
            myisam.Columns.Add(new ScannedColumn
            {
                Name = "id",
                Type = LogicalType.Int64,
                Nullable = false,
                PrimaryKey = true,
                AutoIncrement = true
            });
            result.Tables.Add(myisam);

            var defaultTable = new ScannedTable { Name = "journal", Engine = "InnoDB", Charset = "utf8mb4" };
            defaultTable.Columns.Add(new ScannedColumn
            {
                Name = "id",
                Type = LogicalType.Int32,
                Nullable = false,
                PrimaryKey = true
            });
            result.Tables.Add(defaultTable);

            return result;
        }

        [Fact]
        public void Generate_ShouldEmitDialectRawSql_ForNonDefaultTableOptions()
        {
            var xml = new BaselineXmlWriter().Generate(CreateResult(), "tester", "2026-12-01", "test");

            Assert.Contains("<rawSql name=\"useraccess\">", xml);
            Assert.Contains(
                "<sql dialect=\"mysql\">ALTER TABLE `useraccess` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin ROW_FORMAT=DYNAMIC;</sql>",
                xml);
            Assert.Contains("<sql dialect=\"mariadb\">", xml);
            Assert.DoesNotContain("<rawSql name=\"journal\">", xml);
        }

        [Fact]
        public void Generate_ShouldSkipDefaultTableOptions()
        {
            var result = CreateResult();
            var table = result.Tables[0];
            table.Engine = "InnoDB";
            table.Charset = "utf8mb4";
            table.Collation = null;
            table.RowFormat = null;

            var xml = new BaselineXmlWriter().Generate(result, "tester", "2026-12-01", "test");

            Assert.DoesNotContain("<rawSql", xml);
        }

        [Fact]
        public void Generate_ShouldEscapeBacktickInTableName()
        {
            var result = CreateResult();
            result.Tables[0].Name = "we`ird";

            var xml = new BaselineXmlWriter().Generate(result, "tester", "2026-12-01", "test");

            Assert.Contains("ALTER TABLE `we``ird` ENGINE=MyISAM", xml);
        }

        [Fact]
        public void Generate_ShouldEscapeControlChars_InComment()
        {
            var result = CreateResult();
            result.Tables[0].Columns[0].Comment = "a\r\nb";

            var xml = new BaselineXmlWriter().Generate(result, "tester", "2026-12-01", "test");

            Assert.DoesNotContain("\r", xml);
            Assert.Contains("comment=\"a&#13;&#10;b\"", xml);
        }

        [Fact]
        public void Generate_ShouldNormalizeBooleanDefault()
        {
            var result = CreateResult();
            result.Tables[0].Columns[0].Type = LogicalType.Boolean;
            result.Tables[0].Columns[0].DefaultValue = "0";

            var xml = new BaselineXmlWriter().Generate(result, "tester", "2026-12-01", "test");

            Assert.Contains("defaultValue=\"false\"", xml);
        }

        [Fact]
        public void Generate_PgTablespace_ShouldEmitPostgreSqlNode()
        {
            var result = new ScanResult { Dialect = "postgresql" };
            var table = new ScannedTable { Name = "orders", Tablespace = "fastspace" };
            table.Columns.Add(new ScannedColumn
            {
                Name = "id",
                Type = LogicalType.Int64,
                Nullable = false,
                PrimaryKey = true
            });
            result.Tables.Add(table);

            var xml = new BaselineXmlWriter().Generate(result, "tester", "2026-12-02", "test");

            Assert.Contains("<sql dialect=\"postgresql\">ALTER TABLE &quot;orders&quot; SET TABLESPACE &quot;fastspace&quot;;</sql>", xml);
            Assert.DoesNotContain("dialect=\"mysql\"", xml);
        }

        [Fact]
        public void Generate_PgWithoutTablespace_ShouldEmitNoRawSql()
        {
            var result = new ScanResult { Dialect = "postgresql" };
            var table = new ScannedTable { Name = "orders" };
            table.Columns.Add(new ScannedColumn
            {
                Name = "id",
                Type = LogicalType.Int64,
                Nullable = false,
                PrimaryKey = true
            });
            result.Tables.Add(table);

            var xml = new BaselineXmlWriter().Generate(result, "tester", "2026-12-02", "test");

            Assert.DoesNotContain("<rawSql", xml);
        }
    }
}
