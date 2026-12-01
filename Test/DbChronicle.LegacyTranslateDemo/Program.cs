using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using DbChronicle.Common.Enums;
using DbChronicle.Compilation.Compiler;
using DbChronicle.Compilation.Dialects;
using DbChronicle.Configuration;
using DbChronicle.Models;
using DbChronicle.Parsing;

namespace DbChronicle.LegacyTranslateDemo
{
    internal static class Program
    {
        private const string DefaultInput = @"C:\Users\Administrator.DESKTOP-GE3BNNM\Desktop\DbChronicle Test\LogicModels";
        private const string DefaultOutput = @"C:\Users\Administrator.DESKTOP-GE3BNNM\Desktop\DbChronicle Test\Newfile";

        private static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = Encoding.UTF8;
                return Run(Settings.Parse(args));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("翻译失败：" + ex.Message);
                return 1;
            }
        }

        private static int Run(Settings settings)
        {
            if (!Directory.Exists(settings.Input))
            {
                throw new DirectoryNotFoundException("逻辑模型目录不存在：" + settings.Input);
            }

            Directory.CreateDirectory(settings.Output);

            var parser = new ChangeUnitParser(new DbChronicleConfig { BaseDirectory = settings.Input });
            var files = Directory.GetFiles(settings.Input, "????????00.xml", SearchOption.TopDirectoryOnly)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var units = new List<ChangeUnit>();
            foreach (var file in files)
            {
                var unit = parser.Parse(file);
                var errors = unit.Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
                if (errors.Length > 0)
                {
                    Console.Error.WriteLine("解析错误 " + Path.GetFileName(file) + "：" + string.Join("；", errors.Select(x => x.ToString())));
                }
                units.Add(unit);
            }

            units = ChangeUnitLoader.Sort(units).ToList();

            var selected = string.IsNullOrEmpty(settings.ChangeIds)
                ? units
                : units.Where(x => settings.ChangeIdSet.Contains(x.Id)).ToList();

            if (selected.Count == 0)
            {
                throw new InvalidOperationException("没有匹配的变更单元：" + settings.ChangeIds);
            }

            var config = new DbChronicleConfig { BaseDirectory = settings.Input };
            config.Database.Dialect = settings.Dialect;
            config.Database.Version = settings.DbVersion;

            var options = new CompilerOptions
            {
                IncrementalModify = settings.IncrementalModify,
                IncludeComments = false,
                StatementDelimiter = null
            };

            var dialect = DialectFactory.Create(settings.Dialect, settings.DbVersion,
                new DialectContext { IncrementalModify = settings.IncrementalModify });

            var diagnostics = new StringBuilder();
            var failures = 0;
            var statementCount = 0;

            foreach (var unit in selected)
            {
                try
                {
                    var model = settings.IncrementalModify
                        ? new StructureModelBuilder().Build(units, unit.Id)
                        : null;
                    var result = new SchemaCompiler(dialect, options, model).Compile(unit);

                    var lines = result.Statements.Select(x => Flatten(x.Text)).Where(x => x.Length > 0).ToArray();
                    var datePart = unit.Id.Length >= 8 ? unit.Id.Substring(0, 8) : unit.Id;
                    string fileName;
                    switch (settings.OutputNameStyle)
                    {
                        case "legacy":
                            fileName = "update_db_" + datePart + ".sql";
                            break;
                        case "unit":
                            fileName = unit.Id + ".sql";
                            break;
                        default:
                            fileName = unit.Id + "." + settings.Dialect + ".sql";
                            break;
                    }
                    var path = Path.Combine(settings.Output, fileName);
                    File.WriteAllText(path, lines.Length == 0 ? "" : string.Join("\n", lines) + "\n", new UTF8Encoding(false));

                    statementCount += lines.Length;
                    foreach (var diagnostic in result.Diagnostics)
                    {
                        diagnostics.AppendLine(unit.Id + "\t" + diagnostic);
                    }

                    Console.WriteLine(unit.Id + "\t" + lines.Length + "\t" + path);
                }
                catch (Exception ex)
                {
                    failures++;
                    diagnostics.AppendLine(unit.Id + "\terror\t" + ex.Message);
                    Console.Error.WriteLine(unit.Id + " 编译失败：" + ex.Message);
                }
            }

            var metaDirectory = string.IsNullOrEmpty(settings.MetaDir) ? settings.Output : settings.MetaDir;
            Directory.CreateDirectory(metaDirectory);
            File.WriteAllText(Path.Combine(metaDirectory, "_diagnostics.txt"), diagnostics.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(metaDirectory, "_units.txt"),
                string.Join("\n", selected.Select(x => x.Id + "\t" + x.CurVersion)) + "\n", new UTF8Encoding(false));

            Console.WriteLine("完成：单元 " + selected.Count + "，语句 " + statementCount + "，失败 " + failures + "，输出目录 " + settings.Output);
            return failures == 0 ? 0 : 1;
        }

        private static string Flatten(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }

            var builder = new StringBuilder();
            foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("--", StringComparison.Ordinal))
                {
                    continue;
                }
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }
                builder.Append(line);
            }

            var flattened = builder.ToString().Trim();
            return flattened.EndsWith(";", StringComparison.Ordinal)
                ? flattened.Substring(0, flattened.Length - 1).TrimEnd()
                : flattened;
        }

        private sealed class Settings
        {
            public string Input = DefaultInput;
            public string Output = DefaultOutput;
            public string Dialect = "mysql";
            public string DbVersion = "5.7";
            public string ChangeIds = "";
            public string OutputNameStyle = "legacy";
            public string MetaDir = "";
            public bool IncrementalModify = true;

            public HashSet<string> ChangeIdSet
            {
                get
                {
                    var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var id in (ChangeIds ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        result.Add(id.Trim());
                    }
                    return result;
                }
            }

            public static Settings Parse(string[] args)
            {
                var result = new Settings();
                for (var i = 0; i < args.Length; i++)
                {
                    var text = args[i];
                    if (!text.StartsWith("--", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var equals = text.IndexOf('=');
                    var name = equals > 0 ? text.Substring(2, equals - 2) : text.Substring(2);
                    string value;
                    if (equals > 0)
                    {
                        value = text.Substring(equals + 1);
                    }
                    else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        value = args[++i];
                    }
                    else
                    {
                        value = "true";
                    }
                    result.Apply(name, value);
                }
                return result;
            }

            private void Apply(string name, string value)
            {
                switch (name.ToLowerInvariant())
                {
                    case "input":
                        Input = value;
                        break;
                    case "output":
                        Output = value;
                        break;
                    case "name-style":
                        OutputNameStyle = value.ToLowerInvariant();
                        break;
                    case "meta-dir":
                        MetaDir = value;
                        break;
                    case "dialect":
                        Dialect = value;
                        break;
                    case "db-version":
                        DbVersion = value;
                        break;
                    case "id":
                        ChangeIds = value;
                        break;
                    case "incremental-modify":
                        IncrementalModify = !value.Equals("false", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "no-incremental-modify":
                        IncrementalModify = false;
                        break;
                    default:
                        throw new ArgumentException("未知参数：--" + name);
                }
            }
        }
    }
}
