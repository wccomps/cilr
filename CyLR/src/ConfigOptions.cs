using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CyLR
{
    /// <summary>Command line options given in a collection path file, as option, name and value separated by tabs.</summary>
    internal static class ConfigOptions
    {
        private const string EmbeddedPrefix = "embedded:";

        private static readonly HashSet<string> Flags = new HashSet<string>
        {
            "--legacy-ssh", "--legacy-zip", "--installer", "--no-cleanup", "--no-sftpcleanup",
            "--usnjrnl", "--force-native", "--dry-run", "-q", "-v"
        };

        private static readonly HashSet<string> Secrets = new HashSet<string>
        {
            "-p", "-pf", "-k", "-kp", "-zp", "--s3-secret-key", "--s3-session-token"
        };

        private static readonly HashSet<string> Upload = new HashSet<string>
        {
            "-s", "-u", "-p", "-pf", "-k", "-kp", "-kc", "-hk", "-os", "--legacy-ssh", "--s3-bucket", "--s3-prefix",
            "--s3-region", "--s3-endpoint", "--s3-access-key", "--s3-secret-key", "--s3-session-token"
        };

        private static readonly HashSet<string> Values = new HashSet<string>(
            Upload.Concat(Secrets).Except(Flags).Concat(new[] { "-od", "-of", "-l", "-zl", "--format", "--max-size" }));

        public static bool IsAllowed(string name)
        {
            return Flags.Contains(name) || Values.Contains(name);
        }

        /// <summary>Puts the options of the path file in use before those of the command line, which override them.</summary>
        /// <param name="bundled">Path file to use if the command line has none, or null.</param>
        public static List<string> Merge(IEnumerable<string> commandLine, string bundled)
        {
            var args = commandLine.ToList();
            var given = new HashSet<string>();
            string path = null;
            var bundling = false;
            var others = false;
            for (var i = 0; i < args.Count; i++)
            {
                switch (args[i])
                {
                    case "--help":
                    case "-h":
                    case "/?":
                    case "--version":
                        return args;
                    case "-c":
                    case "-d":
                        path = ++i < args.Count ? args[i] : null;
                        break;
                    case "--bundle":
                        bundling = true;
                        i++;
                        break;
                    case "":
                        break;
                    default:
                        others = true;
                        given.Add(args[i]);
                        if (Values.Contains(args[i])) i++;
                        break;
                }
            }
            if (bundling && others)
            {
                throw new ArgumentException("--bundle only stores the path file. Add other options to that file, as lines of type option.");
            }

            var text = path == null ? bundled : File.Exists(path) ? Read(path) : null;
            if (text == null) return args;

            // Never send credentials from the file to another server
            var otherServer = given.Overlaps(new[] { "-s", "--s3-bucket", "--s3-endpoint" });
            return Parse(text)
                .Where(option => !given.Contains(option.Name) && !(otherServer && Upload.Contains(option.Name)))
                .SelectMany(option => option.Value == null ? new[] { option.Name } : new[] { option.Name, option.Value })
                .Concat(args).ToList();
        }

        /// <summary>Replaces key and password files with their content.</summary>
        public static string Embed(string text, out bool hasSecrets)
        {
            hasSecrets = Parse(text).Any(option => Secrets.Contains(option.Name));
            var lines = Lines(text).Select(line =>
            {
                if (!IsOption(line)) return line;
                var option = ParseLine(line);
                switch (option.Name)
                {
                    case "-pf":
                        return $"option\t-p\t{Arguments.ReadFirstLine(option.Value)}";
                    case "-k":
                    case "-kc":
                        return IsEmbedded(option.Value) ? line
                            : $"option\t{option.Name}\t{EmbeddedPrefix}{Convert.ToBase64String(File.ReadAllBytes(option.Value))}";
                    default:
                        return line;
                }
            });
            return string.Join("\n", lines) + "\n";
        }

        public static bool IsEmbedded(string path)
        {
            return path != null && path.StartsWith(EmbeddedPrefix, StringComparison.Ordinal);
        }

        public static Stream Open(string path)
        {
            return IsEmbedded(path)
                ? new MemoryStream(Convert.FromBase64String(path.Substring(EmbeddedPrefix.Length)))
                : (Stream)File.OpenRead(path);
        }

        private static string Read(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new ArgumentException($"Unable to read '{path}': {e.Message}");
            }
        }

        private static IEnumerable<string> Lines(string text)
        {
            var reader = new StringReader(text);
            string line;
            while ((line = reader.ReadLine()) != null) yield return line;
        }

        private static bool IsOption(string line)
        {
            return line.StartsWith("option", StringComparison.OrdinalIgnoreCase)
                && (line.Length == 6 || char.IsWhiteSpace(line[6]));
        }

        private static List<(string Name, string Value)> Parse(string text)
        {
            return Lines(text).Where(IsOption).Select(ParseLine).ToList();
        }

        // Messages leave out the value, which may be a secret
        private static (string Name, string Value) ParseLine(string line)
        {
            var parts = line.Split('\t', 3);
            if (parts.Length < 2 || parts[0].Length != 6)
            {
                throw new ArgumentException("Options in a path file must be separated by tabs, such as option<tab>-s<tab>server.");
            }
            var name = parts[1].Trim();
            var value = parts.Length > 2 ? parts[2] : string.Empty;
            if (!IsAllowed(name))
            {
                throw new ArgumentException($"'{name.Split(' ')[0]}' is not an option that can be used in a path file.");
            }
            if (Flags.Contains(name))
            {
                if (value.Trim().Length > 0) throw new ArgumentException($"Option '{name}' in the path file does not take a value.");
                return (name, null);
            }
            if (value.Length == 0) throw new ArgumentException($"Option '{name}' in the path file needs a value.");
            // Passwords may contain percent signs
            return (name, Secrets.Contains(name) && name != "-pf" && name != "-k" ? value : Environment.ExpandEnvironmentVariables(value));
        }
    }
}
