// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Script.Patcher
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

    internal sealed class InventoryScriptPatcher : IPalScriptPatcher
    {
        internal const string FileName = "inventory-script-rules.json";

        private readonly IPalScriptPatcher _basePatcher;
        private readonly Dictionary<(int CodePage, PalScriptType ScriptType, string ScriptFile, uint ScriptId, string Description, long Offset), Rule> _rules;

        private InventoryScriptPatcher(IPalScriptPatcher basePatcher,
            Dictionary<(int CodePage, PalScriptType ScriptType, string ScriptFile, uint ScriptId, string Description, long Offset), Rule> rules)
        {
            _basePatcher = basePatcher;
            _rules = rules;
        }

        public Dictionary<string, ICommand> PatchedCommands => _basePatcher.PatchedCommands;

        internal static IPalScriptPatcher Load(IPalScriptPatcher basePatcher, string path, Func<int, bool> itemExists)
        {
            if (!File.Exists(path))
                return basePatcher;

            try
            {
                string contents = File.ReadAllText(path);
                var json = JArray.Parse(contents,
                    new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                foreach (JObject entry in json.Descendants().OfType<JObject>())
                {
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (entry.Properties().Any(property => !names.Add(property.Name)))
                        throw new FormatException("Duplicate property in inventory script rule.");
                }

                var settings = new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error };
                var rules = JsonConvert.DeserializeObject<Rule[]>(contents, settings);

                var bySite = new Dictionary<(int CodePage, PalScriptType ScriptType, string ScriptFile, uint ScriptId, string Description, long Offset), Rule>();
                foreach (Rule rule in rules)
                {
                    if (rule?.ScriptType == PalScriptType.Scene && string.IsNullOrEmpty(rule.ScriptFile))
                        throw new FormatException("Scene inventory script rules require scriptFile (for example, t01.sce).");
                    if (!IsValid(rule, itemExists))
                        throw new FormatException("Invalid inventory script rule.");

                    var site = (rule.CodePage, rule.ScriptType, NormalizeSceneFile(rule.ScriptType, rule.ScriptFile),
                        rule.ScriptId, rule.Description, rule.Offset);
                    if (!bySite.TryAdd(site, rule))
                        throw new FormatException("Duplicate inventory script rule for the same call site.");
                }

                return new InventoryScriptPatcher(basePatcher, bySite);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
            {
                EngineLogger.LogWarning($"Ignoring {FileName}: {ex.Message}");
                return basePatcher;
            }
        }

        private static bool IsValid(Rule rule, Func<int, bool> itemExists)
        {
            if (rule == null || rule.CodePage is not (936 or 950) || !Enum.IsDefined(typeof(PalScriptType), rule.ScriptType)
                || rule.Description == null || rule.Offset < 0)
                return false;

            if (rule.ScriptType == PalScriptType.Scene &&
                (string.IsNullOrEmpty(rule.ScriptFile) || !rule.ScriptFile.EndsWith(".sce", StringComparison.OrdinalIgnoreCase) ||
                    rule.ScriptFile.Length <= 4 || !rule.ScriptFile[..^4].All(character =>
                        character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')))
                return false;

            if (rule.Reward is { } reward && rule.TurnIn == null)
            {
                if (!itemExists(reward.ExpectedItemId) || (reward.ActorId == -1
                        ? reward.Slot != -1
                        : reward.ActorId < 0 || reward.Slot is < 0 or > 5))
                    return false;

                var changes = reward.LinkedChanges;
                if (changes == null || changes.Length % 2 != 0)
                    return false;

                for (int index = 0; index < changes.Length; index += 2)
                {
                    if (changes[index] == reward.ExpectedItemId || !itemExists(changes[index]) || changes[index + 1] == 0)
                        return false;
                }

                return true;
            }

            return rule.Reward == null && rule.TurnIn?.Candidates is { Length: > 0 } candidates &&
                candidates.All(itemExists);
        }

        private static string NormalizeSceneFile(PalScriptType scriptType, string scriptFile) =>
            scriptType == PalScriptType.Scene ? scriptFile?.ToLowerInvariant() : null;

        public bool TryPatchCommandInScript(PalScriptType scriptType, uint scriptId, string scriptDescription,
            long positionInScript, int codepage, ICommand command, out ICommand fixedCommand, string scriptFile = null)
        {
            bool patched = _basePatcher.TryPatchCommandInScript(scriptType, scriptId, scriptDescription, positionInScript,
                codepage, command, out fixedCommand, scriptFile);
            // A notification-only fix must not discard the site's configured linked rewards.
            bool silent = fixedCommand is InventoryGrantRewardCommand { SuppressPrimaryNotification: true };
            if (patched && !silent)
                return true;

            var site = (codepage, scriptType, NormalizeSceneFile(scriptType, scriptFile),
                scriptId, scriptDescription, positionInScript);
            if (!_rules.TryGetValue(site, out Rule rule))
                return patched;

            if (rule.Reward is { } reward && command is InventoryAddItemCommand grant &&
                grant.ItemId == reward.ExpectedItemId)
            {
                fixedCommand = new InventoryGrantRewardCommand(grant.ItemId, grant.Count, reward.ActorId,
                    reward.Slot, reward.LinkedChanges)
                {
                    SuppressPrimaryNotification = silent
                };
                return true;
            }

            if (rule.TurnIn is { } turnIn && command is ScriptVarSetValueCommand assignment &&
                assignment.Variable == turnIn.ExpectedVariable && assignment.Value == turnIn.ExpectedValue)
            {
                fixedCommand = new InventoryConsumeFirstCommand(assignment.Variable, turnIn.Candidates);
                return true;
            }

            return patched;
        }

        private sealed class Rule
        {
            [JsonProperty(Required = Required.Always)]
            public int CodePage
            {
                get; set;
            }

            [JsonProperty(Required = Required.Always)]
            public PalScriptType ScriptType
            {
                get; set;
            }

            // Scene rules must identify the source SCE; block IDs and descriptions repeat between cities.
            public string ScriptFile
            {
                get; set;
            }

            [JsonProperty(Required = Required.Always)]
            public uint ScriptId
            {
                get; set;
            }

            [JsonProperty(Required = Required.Always)]
            public string Description
            {
                get; set;
            }

            [JsonProperty(Required = Required.Always)]
            public long Offset
            {
                get; set;
            }

            public RewardRule Reward
            {
                get; set;
            }

            public TurnInRule TurnIn
            {
                get; set;
            }
        }

        private sealed class RewardRule
        {
            [JsonProperty(Required = Required.Always)]
            public int ExpectedItemId
            {
                get; set;
            }

            public int ActorId { get; set; } = -1;
            public int Slot { get; set; } = -1;
            public int[] LinkedChanges { get; set; } = Array.Empty<int>();
        }

        private sealed class TurnInRule
        {
            [JsonProperty(Required = Required.Always)]
            public ushort ExpectedVariable
            {
                get; set;
            }

            [JsonProperty(Required = Required.Always)]
            public int ExpectedValue
            {
                get; set;
            }

            [JsonProperty(Required = Required.Always)]
            public int[] Candidates
            {
                get; set;
            }
        }
    }
}
