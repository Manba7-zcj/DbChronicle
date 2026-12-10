using System.IO;
using System.Text;
using System.Xml.Linq;
using System.Xml;
using System;

using DbChronicle.Compilation.Dialects;

namespace DbChronicle.Configuration
{
    public static class ConfigLoader
    {
        public const string DefaultFileName = "DbchronicleConfig.xml";

        public static DbChronicleConfig Load(string configPath)
        {
            var fullPath = DbChronicleUserDirectory.Resolve(configPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("配置文件不存在：" + fullPath, fullPath);
            }

            XDocument document;
            using (var stream = File.OpenRead(fullPath))
            {
                document = XDocument.Load(stream, LoadOptions.None);
            }

            var root = document.Root;
            if (root == null)
            {
                throw new InvalidOperationException("配置文件内容为空：" + fullPath);
            }

            var config = new DbChronicleConfig();
            config.ConfigPath = fullPath;
            config.BaseDirectory = Path.GetDirectoryName(fullPath) ?? DbChronicleUserDirectory.Current;

            var component = root.Element("component");
            if (component != null)
            {
                config.Component.Name = Attr(component, "name") ?? config.Component.Name;
                config.Component.Version = Attr(component, "version") ?? config.Component.Version;
            }

            var database = root.Element("database");
            if (database != null)
            {
                config.Database.Dialect = Attr(database, "dialect") ?? config.Database.Dialect;
                config.Database.Version = Attr(database, "version") ?? config.Database.Version;
                config.Database.CapabilityLevel = Attr(database, "capabilityLevel");
            }

            var environment = root.Element("environment");
            if (environment != null && !string.IsNullOrEmpty(environment.Value.Trim()))
            {
                config.Environment = environment.Value.Trim();
            }

            var paths = root.Element("paths");
            if (paths != null)
            {
                config.Paths.Migrations = Attr(paths, "migrations") ?? config.Paths.Migrations;
                config.Paths.VersionLog = Attr(paths, "versionLog") ?? config.Paths.VersionLog;
                config.Paths.Output = Attr(paths, "output") ?? config.Paths.Output;
                config.Paths.Releases = Attr(paths, "releases") ?? config.Paths.Releases;
            }

            var baseline = root.Element("baseline");
            if (baseline != null)
            {
                config.Baseline.Frozen = BoolAttr(baseline, "frozen", config.Baseline.Frozen);
            }

            var options = root.Element("options");
            if (options != null)
            {
                config.Options.QuoteIdentifiers = BoolAttr(options, "quoteIdentifiers", config.Options.QuoteIdentifiers);
                config.Options.IncludeComments = BoolAttr(options, "includeComments", config.Options.IncludeComments);
                config.Options.IncludeRollback = BoolAttr(options, "includeRollback", config.Options.IncludeRollback);
                config.Options.StatementDelimiter = Attr(options, "statementDelimiter") ?? config.Options.StatementDelimiter;
                config.Options.LockTimeoutSeconds = IntAttr(options, "lockTimeoutSeconds", config.Options.LockTimeoutSeconds);
                config.Options.IncrementalModify = BoolAttr(options, "incrementalModify", config.Options.IncrementalModify);
                config.Options.CommitScope = Attr(options, "commitScope") ?? config.Options.CommitScope;
                config.Options.CommitBatchSize = IntAttr(options, "commitBatchSize", config.Options.CommitBatchSize);
                config.Options.StrictReferenceCheck = BoolAttr(options, "strictReferenceCheck", config.Options.StrictReferenceCheck);
                config.Options.AllowLateSubmission = BoolAttr(options, "allowLateSubmission", config.Options.AllowLateSubmission);
                config.Options.VersionDriftPolicy = Attr(options, "versionDriftPolicy") ?? config.Options.VersionDriftPolicy;
            }

            Normalize(config);
            return config;
        }

        public static DbChronicleConfig CreateDefault()
        {
            var config = new DbChronicleConfig();
            config.BaseDirectory = DbChronicleUserDirectory.Current;
            Normalize(config);
            return config;
        }

        public static DbChronicleConfig CreateDefaultForDialect(string dialect)
        {
            var config = CreateDefault();
            var normalized = DialectFactory.Normalize(dialect);
            if (!DialectFactory.IsSupported(normalized))
            {
                throw new ArgumentException(
                    "不支持的数据库类型：" + dialect + "（可选：" + string.Join(" / ", DialectFactory.SupportedDialects) + "）",
                    "dialect");
            }

            config.Database.Dialect = normalized;
            config.Database.Version = DialectFactory.DefaultVersionOf(normalized);
            return config;
        }

        public static DbChronicleConfig CreateDefault(string configPath)
        {
            var config = CreateDefault();
            config.ConfigPath = DbChronicleUserDirectory.Resolve(configPath);
            config.BaseDirectory = Path.GetDirectoryName(config.ConfigPath) ?? DbChronicleUserDirectory.Current;
            return config;
        }

        public static void Save(DbChronicleConfig config, string configPath)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }

            var document = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement("dbchronicle",
                    new XElement("component",
                        new XAttribute("name", config.Component.Name ?? "DbChronicle"),
                        new XAttribute("version", config.Component.Version ?? "1.0.0")),
                    new XElement("database",
                        new XAttribute("dialect", config.Database.Dialect ?? ""),
                        new XAttribute("version", config.Database.Version
                            ?? (string.IsNullOrEmpty(config.Database.Dialect) ? "" : DialectFactory.DefaultVersionOf(config.Database.Dialect))),
                        new XAttribute("capabilityLevel", config.Database.CapabilityLevel ?? "")),
                    new XElement("environment", config.Environment ?? "dev"),
                    new XElement("paths",
                        new XAttribute("migrations", config.Paths.Migrations ?? "migrations"),
                        new XAttribute("versionLog", config.Paths.VersionLog ?? "version_log/${environment}"),
                        new XAttribute("output", config.Paths.Output ?? "output"),
                        new XAttribute("releases", config.Paths.Releases ?? "releases")),
                    new XElement("baseline",
                        new XAttribute("frozen", config.Baseline.Frozen ? "true" : "false")),
                    new XElement("options",
                        new XAttribute("quoteIdentifiers", config.Options.QuoteIdentifiers ? "true" : "false"),
                        new XAttribute("includeComments", config.Options.IncludeComments ? "true" : "false"),
                        new XAttribute("includeRollback", config.Options.IncludeRollback ? "true" : "false"),
                        new XAttribute("statementDelimiter", config.Options.StatementDelimiter ?? ";"),
                        new XAttribute("lockTimeoutSeconds", config.Options.LockTimeoutSeconds),
                        new XAttribute("incrementalModify", config.Options.IncrementalModify ? "true" : "false"),
                        new XAttribute("commitScope", config.Options.CommitScope ?? "unit"),
                        new XAttribute("commitBatchSize", config.Options.CommitBatchSize),
                        new XAttribute("strictReferenceCheck", config.Options.StrictReferenceCheck ? "true" : "false"),
                        new XAttribute("allowLateSubmission", config.Options.AllowLateSubmission ? "true" : "false"),
                        new XAttribute("versionDriftPolicy", config.Options.VersionDriftPolicy ?? "warn"))));

            var fullPath = DbChronicleUserDirectory.Resolve(configPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "  ",
                Encoding = new UTF8Encoding(false)
            };

            using (var writer = XmlWriter.Create(fullPath, settings))
            {
                document.Save(writer);
            }
        }

        private static string Attr(XElement element, string name)
        {
            var attribute = element == null ? null : element.Attribute(name);
            return attribute == null ? null : attribute.Value;
        }

        private static bool BoolAttr(XElement element, string name, bool fallback)
        {
            var value = Attr(element, name);
            bool parsed;
            return value != null && bool.TryParse(value, out parsed) ? parsed : fallback;
        }

        private static int IntAttr(XElement element, string name, int fallback)
        {
            var value = Attr(element, name);
            int parsed;
            return value != null && int.TryParse(value, out parsed) ? parsed : fallback;
        }

        private static void Normalize(DbChronicleConfig config)
        {
            if (config.Component == null)
            {
                config.Component = new ComponentSettings();
            }
            if (config.Database == null)
            {
                config.Database = new DatabaseSettings();
            }
            if (config.Paths == null)
            {
                config.Paths = new PathSettings();
            }
            if (config.Baseline == null)
            {
                config.Baseline = new BaselineSettings();
            }
            if (config.Options == null)
            {
                config.Options = new OptionSettings();
            }
            if (string.IsNullOrEmpty(config.Environment))
            {
                config.Environment = "dev";
            }
            if (config.Options.LockTimeoutSeconds < 0)
            {
                config.Options.LockTimeoutSeconds = 0;
            }
            if (config.Options.LockTimeoutSeconds > 300)
            {
                config.Options.LockTimeoutSeconds = 300;
}
}
}
}
