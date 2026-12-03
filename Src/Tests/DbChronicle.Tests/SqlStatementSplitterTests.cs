using DbChronicle.Compilation.Compiler;
using Xunit;

namespace DbChronicle.Tests
{
    public class SqlStatementSplitterTests
    {
        [Fact]
        public void Split_ShouldSplitDollarQuoteFunction_WhenNextStatementHasNoSemicolon()
        {
            var script = "CREATE OR REPLACE FUNCTION public.f() RETURNS trigger LANGUAGE plpgsql "
                + "AS $function$\nBEGIN\n  RETURN NEW;\nEND $function$\n\n"
                + "CREATE TRIGGER trg BEFORE UPDATE ON public.t FOR EACH ROW EXECUTE FUNCTION public.f();";

            var statements = SqlStatementSplitter.Split(script, "postgresql");

            Assert.Equal(2, statements.Count);
            Assert.Contains("CREATE OR REPLACE FUNCTION", statements[0]);
            Assert.Contains("END $function$", statements[0]);
            Assert.Contains("CREATE TRIGGER", statements[1]);
        }

        [Fact]
        public void Split_ShouldNotSplit_OnFunctionTrailingModifiers()
        {
            var script = "CREATE OR REPLACE FUNCTION public.f() RETURNS int "
                + "AS $function$\nBEGIN\n  RETURN 1;\nEND $function$\nLANGUAGE plpgsql IMMUTABLE STRICT;";

            var statements = SqlStatementSplitter.Split(script, "postgresql");

            Assert.Single(statements);
            Assert.Contains("LANGUAGE plpgsql IMMUTABLE STRICT", statements[0]);
        }

        [Fact]
        public void Split_ShouldNotSplit_WhenSemicolonPresent()
        {
            var script = "CREATE OR REPLACE FUNCTION public.f() RETURNS int "
                + "AS $function$\nBEGIN\n  RETURN 1;\nEND $function$;\n"
                + "SELECT 1;";

            var statements = SqlStatementSplitter.Split(script, "postgresql");

            Assert.Equal(2, statements.Count);
            Assert.Contains("END $function$", statements[0]);
            Assert.Equal("SELECT 1", statements[1]);
        }
    }
}
