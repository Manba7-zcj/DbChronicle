using System;
using System.Collections.Generic;
using System.IO;

namespace DbChronicle.Configuration
{
    internal static class DbChronicleUserDirectory
    {
        private const string FolderName = "DbChronicleConfig";

        private static readonly Lazy<string> Root = new Lazy<string>(ResolveRoot, true);

        public static string Current
        {
            get { return Root.Value; }
        }

        public static string Resolve(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
            {
                return Current;
            }

            if (Path.IsPathRooted(relativePath))
            {
                return Path.GetFullPath(relativePath);
            }

            return Path.GetFullPath(Path.Combine(Current, relativePath));
        }

        private static string ResolveRoot()
        {
            var errors = new List<string>();
            foreach (string root in EnumerateRoots())
            {
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                string candidate = Path.Combine(root, FolderName);
                try
                {
                    Directory.CreateDirectory(candidate);
                    string probe = Path.Combine(candidate, ".write-test-" + Guid.NewGuid().ToString("N"));
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return Path.GetFullPath(candidate);
                }
                catch (Exception ex)
                {
                    errors.Add(candidate + ": " + ex.Message);
                }
            }

            throw new IOException("无法创建可写的 DbChronicle 用户目录：" + string.Join("；", errors));
        }

        private static IEnumerable<string> EnumerateRoots()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.GetTempPath();
        }
    }
}
