using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using System.Xml;
using System.Xml.Linq;

using DbChronicle.Configuration;
using DbChronicle.Models;

namespace DbChronicle.Parsing
{
    public sealed class ChangeUnitLoader
    {
        private readonly DbChronicleConfig _config;
        private readonly ChangeUnitParser _parser;
        private readonly IReadOnlyList<XmlDocument> _changeUnits;

        public ChangeUnitLoader(DbChronicleConfig config)
        {
            _config = config;
            _parser = new ChangeUnitParser(config);
            _changeUnits = null;
        }

        public ChangeUnitLoader(DbChronicleConfig config, IReadOnlyList<XmlDocument> changeUnits)
        {
            _config = config;
            _parser = new ChangeUnitParser(config);
            _changeUnits = changeUnits ?? throw new ArgumentNullException(nameof(changeUnits));
        }

        public ChangeUnitParser Parser
        {
            get { return _parser; }
        }

        public string MigrationsDirectory
        {
            get { return _config.ResolveMigrationsPath(); }
        }

        public IReadOnlyList<ChangeUnit> LoadAll()
        {
            if (_changeUnits != null)
            {
                var loaded = new List<ChangeUnit>();
                foreach (var document in _changeUnits)
                {
                    if (!IsChangeUnitDocument(document))
                    {
                        continue;
                    }

                    loaded.Add(_parser.Parse(document));
                }

                return Sort(loaded);
            }

            var directory = MigrationsDirectory;
            var units = new List<ChangeUnit>();
            if (!Directory.Exists(directory))
            {
                return units;
            }

            foreach (var path in Directory.GetFiles(directory, "*.xml")
                .Where(x => !string.Equals(Path.GetFileName(x), ConfigLoader.DefaultFileName, StringComparison.OrdinalIgnoreCase))
                .Where(IsChangeUnitFile)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                units.Add(_parser.Parse(path));
            }

            return Sort(units);
        }

        public static bool IsChangeUnitFile(string path)
        {
            try
            {
                var document = XDocument.Load(path);
                return document.Root != null
                    && string.Equals(document.Root.Name.LocalName, "changeUnit", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool IsChangeUnitDocument(XmlDocument document)
        {
            return document != null
                && document.DocumentElement != null
                && string.Equals(document.DocumentElement.LocalName, "changeUnit", StringComparison.OrdinalIgnoreCase);
        }

        public ChangeUnit LoadOne(string path)
        {
            return _parser.Parse(path);
        }

        public IReadOnlyList<ChangeUnit> LoadPending(string currentChangeId)
        {
            var units = LoadAll();
            if (string.IsNullOrEmpty(currentChangeId))
            {
                return units;
            }

            var result = new List<ChangeUnit>();
            var found = false;
            foreach (var unit in units)
            {
                if (found)
                {
                    result.Add(unit);
                }
                if (string.Equals(unit.Id, currentChangeId, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                }
            }
            return result;
        }

        public StructureModel BuildModel(IReadOnlyList<ChangeUnit> units, string beforeChangeId)
        {
            return new StructureModelBuilder(_config.Database.Dialect, _config.Database.Version).Build(units, beforeChangeId);
        }

        public static IReadOnlyList<ChangeUnit> Sort(IEnumerable<ChangeUnit> units)
        {
            return units
                .OrderBy(x => x.CurVersion ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Id ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
