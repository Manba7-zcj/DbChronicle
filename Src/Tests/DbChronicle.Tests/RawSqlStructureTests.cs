using System.Linq;

using DbChronicle.Models;
using Xunit;

namespace DbChronicle.Tests
{
    public class RawSqlStructureTests
    {
        [Fact]
        public void StructureModel_ShouldCaptureTrigger_FromRawSql()
        {
            var unit = TestSupport.ParseSingle(
                "  <rawSql name=\"t\"><sql dialect=\"postgresql\">"
                + "CREATE TABLE public.t (id bigint);"
                + "CREATE TRIGGER trg_biu BEFORE UPDATE ON public.t FOR EACH ROW EXECUTE FUNCTION public.f();"
                + "</sql></rawSql>",
                false);

            var model = new StructureModelBuilder("postgresql", "18").Build(new[] { unit }, null);

            Assert.True(model.Tables.Count > 0);
            var table = model.Tables.Values.First(x => x.Triggers.Count > 0);
            Assert.Single(table.Triggers);
            Assert.Equal("trg_biu", table.Triggers[0].Name);
            Assert.Contains("CREATE TRIGGER", table.Triggers[0].Sql);
        }
    }
}
