using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using DbChronicle.Executor.AdoNet;
using Xunit;

namespace DbChronicle.IntegrationTests
{
    public class SeedCompletenessTests
    {
        private const string MySqlConn =
            "Server=127.0.0.1;Port=3806;Database=snibemiddlewaredb;Uid=root;Pwd=sa;CharSet=utf8;";

        private const string PgConn =
            "Host=127.0.0.1;Port=6432;Database=snibemiddlewaredb;Username=postgres;Password=sa;";

        private const string SeedPath =
            @"E:\1.WorkDoc\2.LearningDocs\项目文档\DbChronicle\migrations\0000000000_baseline.xml";

        [Fact]
        public void SeedCoversAllTables_BothDialects()
        {
            if (Environment.GetEnvironmentVariable("DBCHRONICLE_CHECK_SEED") != "1")
            {
                return;
            }

            var myTables = new List<string>();
            using (var ex = new AdoNetExecutorFactory("mysql").Create(MySqlConn))
            {
                foreach (var row in ex.Query("SELECT TABLE_NAME FROM information_schema.TABLES "
                    + "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE' ORDER BY TABLE_NAME"))
                {
                    var myName = row.Values.First().ToString();
                    if (SeedDdlDumpTests.IsSystemTable(myName))
                    {
                        continue;
                    }
                    myTables.Add(myName);
                }
            }

            var pgTables = new List<string>();
            using (var ex = new AdoNetExecutorFactory("postgresql").Create(PgConn))
            {
                foreach (var row in ex.Query("SELECT table_name FROM information_schema.tables "
                    + "WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY table_name"))
                {
                    var pgName = row.Values.First().ToString();
                    if (SeedDdlDumpTests.IsIgnoredPgTable(pgName))
                    {
                        continue;
                    }
                    pgTables.Add(pgName);
                }
            }

            var doc = XDocument.Load(SeedPath);
            var nodes = doc.Root.Elements("rawSql").ToList();
            var seedMy = new HashSet<string>(nodes
                .Where(n => n.Elements("sql").Any(s => (string)s.Attribute("dialect") == "mysql"))
                .Select(n => (string)n.Attribute("name")), StringComparer.OrdinalIgnoreCase);
            var seedPg = new HashSet<string>(nodes
                .Where(n => n.Elements("sql").Any(s => (string)s.Attribute("dialect") == "postgresql"))
                .Select(n => (string)n.Attribute("name")), StringComparer.OrdinalIgnoreCase);

            Assert.True(seedMy.Count >= myTables.Count, "seed mysql nodes=" + seedMy.Count);
            Assert.True(seedPg.Count >= pgTables.Count, "seed pg nodes=" + seedPg.Count);
            Assert.Empty(myTables.Where(t => !seedMy.Contains(t)));
            Assert.Empty(pgTables.Where(t => !seedPg.Contains(t)));
            // 两库表集合可能不对称（单边表只输出对应方言节点），此处只守护"全覆盖"。
        }
    }
}