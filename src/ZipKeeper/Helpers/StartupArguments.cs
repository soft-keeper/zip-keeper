using System;
using System.Collections.Generic;
using System.Linq;

namespace ZipKeeper.Helpers
{
    public enum StartupAction
    {
        Default,
        /// <summary>Positional path argument from Explorer / command line.</summary>
        OpenPath,
        ExtractHere,
        ExtractFolder,
        ExtractTo,
        Compress,
        NewArchiveInFolder,
        TestArchive,
        ArchiveInfo,
        RegisterAssociations,
        UnregisterAssociations,
        RegisterContextMenu,
        UnregisterContextMenu,
        RegisterShell,
        UnregisterShell,
    }

    public sealed class StartupCommand
    {
        public StartupAction Action { get; set; } = StartupAction.Default;
        public string? Path { get; set; }
        /// <summary>All path arguments; used by --compress for multi-selection.</summary>
        public List<string> Paths { get; set; } = new List<string>();

        /// <summary>Registration switches run without creating a window and return an exit code.</summary>
        public bool IsHeadless => Action == StartupAction.RegisterAssociations ||
                                  Action == StartupAction.UnregisterAssociations ||
                                  Action == StartupAction.RegisterContextMenu ||
                                  Action == StartupAction.UnregisterContextMenu ||
                                  Action == StartupAction.RegisterShell ||
                                  Action == StartupAction.UnregisterShell;
    }

    public static class StartupArgumentParser
    {
        public static StartupCommand Parse(IReadOnlyList<string> args)
        {
            for (int i = 0; i < args.Count; i++)
            {
                var arg = args[i] ?? "";
                if (!arg.StartsWith("--", StringComparison.Ordinal)) continue;
                var name = arg;
                string? inlineValue = null;
                var equals = arg.IndexOf('=');
                if (equals > 2)
                {
                    name = arg.Substring(0, equals);
                    inlineValue = arg.Substring(equals + 1).Trim('"');
                }

                switch (name.ToLowerInvariant())
                {
                    case "--extract-here":
                        return PathCommand(StartupAction.ExtractHere, args, i, inlineValue);
                    case "--extract-folder":
                        return PathCommand(StartupAction.ExtractFolder, args, i, inlineValue);
                    case "--extract-to":
                        return PathCommand(StartupAction.ExtractTo, args, i, inlineValue);
                    case "--test-archive":
                        return PathCommand(StartupAction.TestArchive, args, i, inlineValue);
                    case "--archive-info":
                        return PathCommand(StartupAction.ArchiveInfo, args, i, inlineValue);
                    case "--compress":
                        return CompressCommand(args, i, inlineValue);
                    case "--new-archive":
                        return PathCommand(StartupAction.NewArchiveInFolder, args, i, inlineValue);
                    case "--register-associations":
                        return new StartupCommand { Action = StartupAction.RegisterAssociations };
                    case "--unregister-associations":
                        return new StartupCommand { Action = StartupAction.UnregisterAssociations };
                    case "--register-context-menu":
                        return new StartupCommand { Action = StartupAction.RegisterContextMenu };
                    case "--unregister-context-menu":
                        return new StartupCommand { Action = StartupAction.UnregisterContextMenu };
                    case "--register-shell":
                        return new StartupCommand { Action = StartupAction.RegisterShell };
                    case "--unregister-shell":
                        return new StartupCommand { Action = StartupAction.UnregisterShell };
                }
            }

            var positional = args.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("-", StringComparison.Ordinal));
            if (!string.IsNullOrWhiteSpace(positional))
                return new StartupCommand { Action = StartupAction.OpenPath, Path = positional };
            return new StartupCommand();
        }

        private static StartupCommand PathCommand(StartupAction action, IReadOnlyList<string> args, int index, string? inlineValue)
        {
            var value = inlineValue;
            if (string.IsNullOrEmpty(value) && index + 1 < args.Count)
                value = args[index + 1];
            value = CleanPath(value);
            return new StartupCommand
            {
                Action = action,
                Path = value,
                Paths = value == null ? new List<string>() : new List<string> { value },
            };
        }

        private static StartupCommand CompressCommand(IReadOnlyList<string> args, int index, string? inlineValue)
        {
            var paths = new List<string>();
            if (!string.IsNullOrWhiteSpace(inlineValue))
            {
                var cleaned = CleanPath(inlineValue);
                if (cleaned != null) paths.Add(cleaned);
            }
            else
            {
                for (int i = index + 1; i < args.Count; i++)
                {
                    var arg = args[i];
                    if (string.IsNullOrWhiteSpace(arg)) continue;
                    if (arg.StartsWith("--", StringComparison.Ordinal)) break;
                    var cleaned = CleanPath(arg);
                    if (cleaned != null) paths.Add(cleaned);
                }
            }
            return new StartupCommand
            {
                Action = StartupAction.Compress,
                Path = paths.FirstOrDefault(),
                Paths = paths,
            };
        }

        private static string? CleanPath(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim().Trim('"');
            return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
        }
    }
}
