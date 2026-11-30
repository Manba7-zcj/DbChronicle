using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System;

namespace DbChronicle.Migrations.Templates
{
    public static class ChangeUnitFactory
    {
        public static string Create(string outputDirectory, string description, string curVersion, string author, string preVersion = null)
        {
            if (string.IsNullOrEmpty(description))
            {
                throw new ArgumentException("变更描述不能为空", "description");
            }

            var authorValue = string.IsNullOrEmpty(author) ? ResolveAuthor() : author;

            Directory.CreateDirectory(outputDirectory);
            var version = string.IsNullOrEmpty(curVersion)
                ? DateTime.Now.ToString("yyyyMMddHH", CultureInfo.InvariantCulture)
                : NormalizeVersion(curVersion);
            var fileName = version + ".xml";
            var path = Path.Combine(outputDirectory, fileName);
            var content = BuildTemplate(version, authorValue, version, preVersion, description);

            try
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(content);
                }

                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
                throw new InvalidOperationException("同一小时已存在变更单元：" + fileName + "，请修改版本号");
            }
        }

        public static string ResolveAuthor()
        {
            var fromEnvironment = Environment.GetEnvironmentVariable("DBCHRONICLE_AUTHOR");
            if (!string.IsNullOrEmpty(fromEnvironment))
            {
                return fromEnvironment;
            }
            return Environment.UserName;
        }

        private static string BuildTemplate(string id, string author, string curVersion, string preVersion, string description)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
            sb.Append("<!--\n");
            sb.Append("  本变更单元一旦应用（写入 version_log），文件即不可修改。\n");
            sb.Append("  修正错误请新增变更单元文件，并用 <depends on=\"本文件 id\"/> 声明依赖。\n");
            sb.Append("-->\n");
            sb.Append("<changeUnit id=\"").Append(id).Append("\" author=\"").Append(Escape(author))
              .Append("\" curVersion=\"").Append(Escape(curVersion)).Append('"');
            if (!string.IsNullOrEmpty(preVersion))
            {
                sb.Append(" preVersion=\"").Append(Escape(preVersion)).Append('"');
            }
            sb.Append(">\n");
            sb.Append("  <description>").Append(Escape(description)).Append("</description>\n");
            sb.Append('\n');
            sb.Append("  <table name=\"TODO\" action=\"ALTER\">\n");
            sb.Append("    <column name=\"TODO\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n");
            sb.Append("  </table>\n");
            sb.Append("</changeUnit>\n");
            return sb.ToString();
        }

        private static string NormalizeVersion(string value)
        {
            return (value ?? "").Trim();
        }

        private static string Escape(string value)
        {
            return (value ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }
    }
}