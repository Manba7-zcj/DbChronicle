using System;

using DbChronicle.Migrations.State;
using DbChronicle.Parsing;

namespace DbChronicle.Cli
{
    public static partial class Commands
    {
        public static int Release(CliArguments args)
        {
            var config = LoadConfig(args);
            var release = args.Get("freeze", null);
            if (string.IsNullOrEmpty(release))
            {
                throw new CliFailureException(ExitCodes.Usage, "用法：release --freeze <yyyyMMddHH> [--sealed-by <who>]");
            }

            release = NormalizeRelease(release.Trim());
            if (!IsReleaseDate(release))
            {
                throw new CliFailureException(ExitCodes.Usage, "release 必须为 yyyyMMddHH：" + release);
            }

            var store = new ReleaseManifestStore(config);
            if (store.Exists(release))
            {
                throw new CliFailureException(ExitCodes.Usage, "封版清单已存在（不可修改）：" + store.PathFor(release));
            }

            var units = new ChangeUnitLoader(config).LoadAll();
            var manifest = store.Freeze(release, units, args.Get("sealed-by", null));
            if (manifest.Units.Count == 0)
            {
                throw new CliFailureException(ExitCodes.Usage, "该 release 下没有变更单元：" + release);
            }

            var path = store.Save(manifest);
            Console.WriteLine("已封版：release " + release + "，单元 " + manifest.Units.Count + " 个");
            Console.WriteLine("清单：" + path);
            Console.WriteLine("dirHash：" + manifest.DirHash);
            return ExitCodes.Success;
        }

        private static string NormalizeRelease(string value)
        {
            if (value.Length == 8)
            {
                return value + "00";
            }
            return value;
        }

        private static bool IsReleaseDate(string value)
        {
            if (value.Length != 10)
            {
                return false;
            }

            foreach (var ch in value)
            {
                if (ch < '0' || ch > '9')
                {
                    return false;
                }
            }

            return true;
        }
    }
}
