using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using DbChronicle.Executor.AdoNet;
using Xunit;

namespace DbChronicle.IntegrationTests
{
    public class SeedDdlDumpTests
    {
        private const string MySqlConn =
            "Server=127.0.0.1;Port=3806;Database=snibemiddlewaredb;Uid=root;Pwd=sa;CharSet=utf8;";

        private const string PgConn =
            "Host=127.0.0.1;Port=6432;Database=snibemiddlewaredb;Username=postgres;Password=sa;";

        [Fact]
        public void DumpRawDdlSeed()
        {
            if (Environment.GetEnvironmentVariable("DBCHRONICLE_DUMP_SEED") != "1")
            {
                return;
            }

            var myTables = new List<string>();
            var myDdl = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var ex = new AdoNetExecutorFactory("mysql").Create(MySqlConn))
            {
                foreach (var row in ex.Query("SELECT TABLE_NAME FROM information_schema.TABLES "
                    + "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE' ORDER BY TABLE_NAME"))
                {
                    var name = row.Values.First().ToString();
                    if (IsSystemTable(name))
                    {
                        continue;
                    }
                    myTables.Add(name);
                    var ddlRows = ex.Query("SHOW CREATE TABLE `" + name.Replace("`", "``") + "`");
                    myDdl[name] = ddlRows[0].Values.Last().ToString();
                }
            }

            var pgTables = new List<string>();
            using (var ex = new AdoNetExecutorFactory("postgresql").Create(PgConn))
            {
                foreach (var row in ex.Query("SELECT table_name FROM information_schema.tables "
                    + "WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY table_name"))
                {
                    var pgName = row.Values.First().ToString();
                    if (IsIgnoredPgTable(pgName))
                    {
                        continue;
                    }
                    pgTables.Add(pgName);
                }
            }

            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
            var unitId = Environment.GetEnvironmentVariable("DBCHRONICLE_SEED_ID") ?? "0000000000_baseline";
            var curVersion = unitId.Length >= 10 ? unitId.Substring(0, 10) : unitId;
            sb.Append("<changeUnit id=\"").Append(unitId).Append("\" author=\"")
                .Append(Environment.GetEnvironmentVariable("DBCHRONICLE_SEED_AUTHOR") ?? "Administrator")
                .Append("\" curVersion=\"").Append(curVersion).Append("\">\n");
            sb.Append("  <description>基线（DDL 模式）：MySQL 3806 与 PostgreSQL 6432 双方言原始建表语句</description>\n\n");

            var allTables = new List<string>(myTables);
            foreach (var table in pgTables)
            {
                if (!myTables.Contains(table))
                {
                    allTables.Add(table);
                }
            }
            allTables.Sort(StringComparer.OrdinalIgnoreCase);

            var pgOnly = new List<string>();
            var myOnly = new List<string>();
            foreach (var table in allTables)
            {
                sb.Append("  <rawSql name=\"").Append(Escape(table)).Append("\">\n");
                string mysqlDdl;
                if (myDdl.TryGetValue(table, out mysqlDdl))
                {
                    sb.Append("    <sql dialect=\"mysql\">").Append(Escape(mysqlDdl.TrimEnd(';'))).Append(";</sql>\n");
                }
                else
                {
                    pgOnly.Add(table);
                }
                if (pgTables.Contains(table))
                {
                    var pgDdl = BuildPgDdl(PgConn, table);
                    if (pgDdl != null)
                    {
                        sb.Append("    <sql dialect=\"postgresql\">").Append(Escape(pgDdl)).Append("</sql>\n");
                    }
                }
                else
                {
                    myOnly.Add(table);
                }
                sb.Append("  </rawSql>\n\n");
            }

            var myViews = new List<string>();
            var myViewDdl = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var ex = new AdoNetExecutorFactory("mysql").Create(MySqlConn))
            {
                foreach (var row in ex.Query("SELECT TABLE_NAME FROM information_schema.VIEWS "
                    + "WHERE TABLE_SCHEMA = DATABASE() ORDER BY TABLE_NAME"))
                {
                    var viewName = row.Values.First().ToString();
                    myViews.Add(viewName);
                    var viewRows = ex.Query("SHOW CREATE VIEW `" + viewName.Replace("`", "``") + "`");
                    myViewDdl[viewName] = viewRows[0]["Create View"].ToString().TrimEnd(';');
                }
            }

            System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "seed-dump-diag.txt"),
                "node=mytables:" + myTables.Count + " pgtables:" + pgTables.Count + "\n");
            var pgViews = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var ex = new AdoNetExecutorFactory("postgresql").Create(PgConn))
            {
                foreach (var row in ex.Query("SELECT c.relname AS name, pg_get_viewdef(c.oid, true) AS def "
                    + "FROM pg_class c WHERE c.relkind = 'v' AND c.relnamespace = 'public'::regnamespace "
                    + "ORDER BY c.relname"))
                {
                    pgViews[row["name"].ToString()] = row["def"].ToString().TrimEnd(';');
                }
            }

            System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "seed-dump-diag.txt"),
                "views:my=" + myViews.Count + " pg=" + pgViews.Count + " mykeys=" + string.Join(",", myViews)
                + " pgkeys=" + string.Join(",", pgViews.Keys) + "\n");
            var allViews = new List<string>(myViews);
            foreach (var view in pgViews.Keys)
            {
                if (!myViews.Contains(view))
                {
                    allViews.Add(view);
                }
            }
            allViews.Sort(StringComparer.OrdinalIgnoreCase);

            foreach (var view in allViews)
            {
                sb.Append("  <rawSql name=\"").Append(Escape(view)).Append("\">\n");
                string myViewDef;
                if (myViewDdl.TryGetValue(view, out myViewDef))
                {
                    sb.Append("    <sql dialect=\"mysql\">").Append(Escape(myViewDef)).Append(";</sql>\n");
                }
                string pgDef;
                if (pgViews.TryGetValue(view, out pgDef))
                {
                    sb.Append("    <sql dialect=\"postgresql\">CREATE OR REPLACE VIEW public.\"")
                        .Append(Escape(view)).Append("\" AS\n").Append(Escape(pgDef)).Append(";</sql>\n");
                }
                sb.Append("  </rawSql>\n\n");
            }


            sb.Append("</changeUnit>\n");

            var target = Environment.GetEnvironmentVariable("DBCHRONICLE_SEED_OUT")
                ?? @"E:\1.WorkDoc\2.LearningDocs\项目文档\DbChronicle\migrations\0000000000_baseline.xml";
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, sb.ToString().Replace("\r\n", "\n"), new UTF8Encoding(false));

            Assert.True(myTables.Count >= 70, "mysql tables=" + myTables.Count);
            Assert.True(File.Exists(target));
        }

        /// <summary>PG 侧遗留表（已不再使用，不进种子库）。</summary>
        internal static bool IsIgnoredPgTable(string name)
        {
            return string.Equals(name, "journal", StringComparison.OrdinalIgnoreCase)
                | string.Equals(name, "machine", StringComparison.OrdinalIgnoreCase)
                | string.Equals(name, "result", StringComparison.OrdinalIgnoreCase)
                | string.Equals(name, "resultdetail", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsSystemTable(string name)
        {
            return name.StartsWith("innodb_", StringComparison.OrdinalIgnoreCase)
                | name.StartsWith("slave_", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildPgDdl(string conn, string table)
        {
            using (var ex = new AdoNetExecutorFactory("postgresql").Create(conn))
            {
                var qualified = "public.\"" + table.Replace("\"", "\"\"") + "\"";
                var regclass = "'" + qualified.Replace("'", "''") + "'::regclass";
                var columns = ex.Query("SELECT a.attname AS name, format_type(a.atttypid, a.atttypmod) AS type, "
                    + "a.attnotnull AS notnull, a.attidentity AS identity, pg_get_expr(d.adbin, d.adrelid) AS def "
                    + "FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum "
                    + "WHERE a.attrelid = " + regclass + " AND a.attnum > 0 AND NOT a.attisdropped ORDER BY a.attnum");
                if (columns.Count == 0)
                {
                    return null;
                }

                var lines = new List<string>();
                foreach (var col in columns)
                {
                    var name = col["name"].ToString();
                    var line = "    \"" + name.Replace("\"", "\"\"") + "\" " + col["type"];
                    var identity = col["identity"] == DBNull.Value ? "" : (col["identity"] == null ? "" : col["identity"].ToString());
                    if (identity == "a")
                    {
                        line += " GENERATED ALWAYS AS IDENTITY";
                    }
                    else if (identity == "d")
                    {
                        line += " GENERATED BY DEFAULT AS IDENTITY";
                    }
                    var def = col["def"] == DBNull.Value ? null : (col["def"] == null ? null : col["def"].ToString());
                    if (!string.IsNullOrEmpty(def))
                    {
                        line += " DEFAULT " + def;
                    }
                    var notNull = col["notnull"] != null & col["notnull"] != DBNull.Value & (bool)col["notnull"];
                    if (notNull)
                    {
                        line += " NOT NULL";
                    }
                    lines.Add(line);
                }

                var constraints = ex.Query("SELECT con.conname AS name, con.contype AS type, a.attname AS col "
                    + "FROM pg_constraint con JOIN pg_attribute a ON a.attrelid = con.conrelid AND a.attnum = ANY(con.conkey) "
                    + "WHERE con.conrelid = " + regclass + " AND con.contype IN ('p','n') "
                    + "ORDER BY con.contype, con.conname, array_position(con.conkey, a.attnum)");
                var pk = constraints.Where(r => r["type"].ToString() == "p").ToList();
                if (pk.Count > 0)
                {
                    lines.Add("    CONSTRAINT \"" + pk[0]["name"] + "\" PRIMARY KEY ("
                        + string.Join(", ", pk.Select(r => "\"" + r["col"] + "\"")) + ")");
                }
                foreach (var nn in constraints.Where(r => r["type"].ToString() == "n"))
                {
                    lines.Add("    CONSTRAINT \"" + nn["name"] + "\" NOT NULL " + nn["col"]);
                }

                var sql = "CREATE TABLE " + qualified + " (\n" + string.Join(",\n", lines) + "\n);";

                var indexes = ex.Query("SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' "
                    + "AND tablename = '" + table.Replace("'", "''") + "' AND indexname NOT LIKE '%_pkey' ORDER BY indexname");
                foreach (var index in indexes)
                {
                    sql += "\n\n" + index["indexdef"].ToString().TrimEnd(' ') + ";";
                }

                var triggers = ex.Query("SELECT pg_get_triggerdef(oid) AS def FROM pg_trigger "
                    + "WHERE tgrelid = " + regclass + " AND NOT tgisinternal");
                var functions = new List<string>();
                foreach (var trigger in triggers)
                {
                    var triggerDef = trigger["def"].ToString();
                    var match = System.Text.RegularExpressions.Regex.Match(triggerDef,
                        @"EXECUTE\s+(?:FUNCTION|PROCEDURE)\s+([A-Za-z_][A-Za-z0-9_\.]*)",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        var fnName = match.Groups[1].Value.Split('.').Last();
                        var fnDefs = ex.Query("SELECT pg_get_functiondef(p.oid) AS def FROM pg_proc p "
                            + "JOIN pg_namespace n ON n.oid = p.pronamespace "
                            + "WHERE p.proname = '" + fnName.Replace("'", "''") + "' AND n.nspname = 'public'");
                        if (fnDefs.Count > 0)
                        {
                            functions.Add(fnDefs[0]["def"].ToString().TrimEnd());
                        }
                    }
                    functions.Add(triggerDef + ";");
                }

                foreach (var fn in functions)
                {
                    sql += "\n\n" + fn;
                }
                return sql;
            }
        }

        private static string Escape(string value)
        {
            return (value ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
