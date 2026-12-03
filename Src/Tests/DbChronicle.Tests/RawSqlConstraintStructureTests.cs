using System.Linq;

using DbChronicle.Models;
using Xunit;

namespace DbChronicle.Tests
{
    public class RawSqlConstraintStructureTests
    {
        [Fact]
        public void StructureModel_ShouldCaptureIndexForeignKeyAndCheck_FromRawSql()
        {
            var unit = TestSupport.ParseSingle(
                "  <rawSql name=\"t\"><sql dialect=\"mysql\">"
                + "CREATE TABLE `child` ("
                + " `id` int NOT NULL,"
                + " `parentid` int DEFAULT NULL,"
                + " `amount` int NOT NULL,"
                + " PRIMARY KEY (`id`),"
                + " KEY `idx_parent` (`parentid`),"
                + " UNIQUE KEY `uk_amount` (`amount`),"
                + " CONSTRAINT `fk_child_parent` FOREIGN KEY (`parentid`) REFERENCES `parent` (`id`) ON DELETE CASCADE,"
                + " CONSTRAINT `ck_amount` CHECK (`amount` >= 0)"
                + ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;"
                + "</sql></rawSql>",
                false);

            var model = new StructureModelBuilder("mysql", "8.0").Build(new[] { unit }, null);
            var table = model.Tables.Values.First(x => x.Name.Contains("child"));

            Assert.Equal(2, table.Indexes.Count);
            Assert.Contains(table.Indexes, x => x.Name == "idx_parent" && !x.Unique);
            Assert.Contains(table.Indexes, x => x.Name == "uk_amount" && x.Unique);

            Assert.Single(table.ForeignKeys);
            var foreignKey = table.ForeignKeys[0];
            Assert.Equal("fk_child_parent", foreignKey.Name);
            Assert.Contains("parentid", foreignKey.Columns);
            Assert.Equal("parent", foreignKey.RefTable);
            Assert.Contains("id", foreignKey.RefColumns);
            Assert.Contains("CASCADE", foreignKey.OnDelete);

            Assert.Single(table.CheckConstraints);
            Assert.Equal("ck_amount", table.CheckConstraints[0].Name);
            Assert.Contains("amount", table.CheckConstraints[0].Expression);
        }

        [Fact]
        public void StructureModel_ShouldCaptureStandaloneCreateIndex_FromRawSql()
        {
            var unit = TestSupport.ParseSingle(
                "  <rawSql name=\"t\"><sql dialect=\"postgresql\">"
                + "CREATE TABLE public.t (id bigint, code character varying(32));"
                + "CREATE UNIQUE INDEX uk_t_code ON public.t (code);"
                + "</sql></rawSql>",
                false);

            var model = new StructureModelBuilder("postgresql", "18").Build(new[] { unit }, null);
            var table = model.Tables.Values.First(x => x.Indexes.Count > 0);

            Assert.Single(table.Indexes);
            Assert.Equal("uk_t_code", table.Indexes[0].Name);
            Assert.True(table.Indexes[0].Unique);
            Assert.Contains("code", table.Indexes[0].Columns);
        }
    }
}
