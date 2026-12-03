using System.Linq;

using DbChronicle.Models;
using Xunit;

namespace DbChronicle.Tests
{
    public class RawSqlTableOptionTests
    {
        [Fact]
        public void StructureModel_ShouldCaptureTableOptionsAndComment_FromMysqlRawSql()
        {
            var unit = TestSupport.ParseSingle(
                "  <rawSql name=\"t\"><sql dialect=\"mysql\">"
                + "CREATE TABLE `parent` (`id` int NOT NULL, PRIMARY KEY (`id`)) "
                + "ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci ROW_FORMAT=DYNAMIC COMMENT='父表';"
                + "</sql></rawSql>",
                false);

            var model = new StructureModelBuilder("mysql", "8.0").Build(new[] { unit }, null);
            var table = model.Tables.Values.First(x => x.Name.Contains("parent"));

            Assert.Equal("InnoDB", table.Engine);
            Assert.Equal("utf8mb4", table.Charset);
            Assert.Equal("utf8mb4_general_ci", table.Collation);
            Assert.Equal("DYNAMIC", table.RowFormat);
            Assert.Equal("父表", table.Comment);
        }

        [Fact]
        public void StructureModel_ShouldCaptureCommentOnTableAndColumn_FromPostgresRawSql()
        {
            var unit = TestSupport.ParseSingle(
                "  <rawSql name=\"t\"><sql dialect=\"postgresql\">"
                + "CREATE TABLE public.t (id bigint NOT NULL, name character varying(32));"
                + "COMMENT ON TABLE public.t IS '表注释';"
                + "COMMENT ON COLUMN public.t.name IS '名称';"
                + "</sql></rawSql>",
                false);

            var model = new StructureModelBuilder("postgresql", "18").Build(new[] { unit }, null);
            var table = model.Tables.Values.First(x => x.Comment == "表注释");
            Assert.Equal("名称", table.Columns["name"].Comment);
        }

        [Fact]
        public void StructureModel_ShouldRemoveIndexAndForeignKey_WhenAlterDrop()
        {
            var unit = TestSupport.ParseSingle(
                "  <rawSql name=\"t\"><sql dialect=\"mysql\">"
                + "CREATE TABLE `child` (`id` int NOT NULL, `pid` int, "
                + " KEY `idx_pid` (`pid`),"
                + " CONSTRAINT `fk_pid` FOREIGN KEY (`pid`) REFERENCES `parent` (`id`));"
                + "ALTER TABLE `child` DROP INDEX `idx_pid`, DROP FOREIGN KEY `fk_pid`;"
                + "</sql></rawSql>",
                false);

            var model = new StructureModelBuilder("mysql", "8.0").Build(new[] { unit }, null);
            var table = model.Tables.Values.First(x => x.Name.Contains("child"));

            Assert.Empty(table.Indexes);
            Assert.Empty(table.ForeignKeys);
        }

        [Fact]
        public void TableModel_Clone_ShouldCopyOptionsIndexesAndTriggers()
        {
            var unit = TestSupport.ParseSingle(
                "  <rawSql name=\"t\"><sql dialect=\"mysql\">"
                + "CREATE TABLE `t` (`id` int NOT NULL, `c` int, KEY `idx_c` (`c`)) ENGINE=InnoDB COMMENT='表';"
                + "</sql></rawSql>",
                false);

            var model = new StructureModelBuilder("mysql", "8.0").Build(new[] { unit }, null);
            var table = model.Tables.Values.First(x => x.Name.Contains("t"));
            table.SetTrigger(new TriggerDefinition { Name = "trg", Table = table.Name, Sql = "CREATE TRIGGER trg" });

            var clone = table.Clone();

            Assert.Equal(table.Engine, clone.Engine);
            Assert.Equal(table.Comment, clone.Comment);
            Assert.Single(clone.Indexes);
            Assert.Single(clone.Triggers);
        }
    }
}
