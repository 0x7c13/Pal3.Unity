// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Constants;
    using Core.DataReader.Scn;

    [Serializable]
    public sealed class ScenePackScope
    {
        public string game = "*";
        public string city = "*";
        public string scene = "*";
        public string model = "*";
        public string type = "*";
        public string layer = "*";

        internal static bool Code(string s) => s is { Length: > 0 and <= 32 } &&
            Array.TrueForAll(s.ToCharArray(), c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_');

        internal void Validate(string edition, bool layered)
        {
            if (game is not ("*" or "PAL3" or "PAL3A") || (edition != "*" && game != "*" && game != edition)
                || (city != "*" && !Code(city)) || (scene != "*" && (!Code(scene) || city == "*"))
                || (model != "*" && (!Code(model) || city == "*"))
                || type is not ("*" or "OutDoor" or "InDoor" or "Maze")
                || (layer != "*" && (!layered || !byte.TryParse(layer, out var n) || layer != n.ToString())))
            {
                throw new InvalidDataException("作用域无效。场景和模型须指定区域，整图效果不能指定 NAV 层。");
            }
        }

        internal int Score(ScnSceneInfo info, int nav)
        {
            static bool Match(string pattern, string value) => pattern == "*" || string.Equals(pattern, value, StringComparison.OrdinalIgnoreCase);
            if (!Match(game, GameConstants.AppName) || !Match(city, info.CityName) || !Match(scene, info.SceneName)
                || !Match(model, info.Model) || !Match(type, info.SceneType.ToString()) || !Match(layer, nav.ToString()))
            {
                return -1;
            }
            int level = scene != "*" ? 4 : model != "*" ? 3 : city != "*" ? 2 : type != "*" ? 1 : 0;
            return level * 2 + (layer == "*" ? 0 : 1);
        }
    }

    [Serializable]
    public sealed partial class ScenePackRule
    {
        [NonSerialized] internal SceneCapability Capability;
        public bool disable;
        public bool append;
        [NonSerialized] internal bool authored;
        public bool merge;
        [NonSerialized] internal Func<ScenePackRule, ScenePackRule> patch;
        public ScenePackScope[] include = { new() };
        public ScenePackScope[] exclude = Array.Empty<ScenePackScope>();

        internal bool Layered => Capability.Layered;

        [NonSerialized] internal Func<ScnSceneInfo, bool> accepts;

        internal int Match(ScnSceneInfo info, int layer)
        {
            if (accepts != null && !accepts(info))
            {
                return -1;
            }
            foreach (var veto in exclude)
            {
                if (veto.Score(info, layer) >= 0)
                {
                    return -1;
                }
            }
            int score = -1;
            foreach (var scope in include)
            {
                score = Math.Max(score, scope.Score(info, layer));
            }
            return score;
        }

    }

    [Serializable]
    public sealed partial class ScenePackRules
    {
        public string id = "custom";
        public string title;
        public string description;
        public string edition = "*";
        public string[] requires = Array.Empty<string>();
        public ScenePackRule[] entries = { new() };

        public string Suffix => ScenePackTarget.Suffix;

    }

    internal sealed partial class ScenePackPlan
    {
        internal readonly struct Winner
        {
            internal readonly ScenePack Pack;
            internal readonly ScenePackRule Rule;
            internal readonly int Score;
            internal readonly string Patch;

            internal bool Enabled => Pack != null && Rule?.disable != true;

            internal Winner(ScenePack pack, ScenePackRule rule, int score, string patch = null)
            {
                Pack = pack;
                Rule = rule;
                Score = score;
                Patch = patch;
            }
        }

        private readonly Dictionary<(string, int), List<Winner>> _chains = new();

        internal Winner Get(string feature, int layer = -1) =>
            _chains.TryGetValue((feature, layer), out var chain) && chain.Count > 0 ? chain[^1] : default;

        internal IEnumerable<Winner> Chain(string feature, int layer) =>
            _chains.TryGetValue((feature, layer), out var chain) ? chain : Enumerable.Empty<Winner>();

        internal bool HasEffects => _chains.Values.Any(chain => chain.Count > 0 && chain[^1].Enabled);

#if UNITY_EDITOR
        internal IEnumerable<KeyValuePair<(string, int), Winner>> Decisions =>
            _chains.SelectMany(pair => pair.Value.Select(w => new KeyValuePair<(string, int), Winner>(pair.Key, w)));

#endif

        // Keep only immutable revision paths, in player order. Include matching merge/disable
        // sources even when a later rule wins. Retaining the full plan would pin the asset cache.
        internal readonly List<string> MatchedRevisions = new();

        internal ScenePackPlan(ScnSceneInfo info, int layers, IEnumerable<ScenePack> packs)
        {
            foreach (var pack in packs)
            {
                bool matched = false;
                foreach (var rule in pack.Rules.entries)
                {
                    bool layered = rule.Layered;
                    for (int layer = layered ? 0 : -1; layer < (layered ? layers : 0); layer++)
                    {
                        int score = rule.Match(info, layer);
                        if (score < 0)
                        {
                            continue;
                        }
                        matched = true;
                        var key = (rule.Capability.Target, layer);
                        if (!_chains.TryGetValue(key, out var list))
                        {
                            _chains[key] = list = new List<Winner>();
                        }
                        list.Add(new Winner(pack, rule, score));
                    }
                }
                if (matched)
                {
                    MatchedRevisions.Add(pack.InstalledPath);
                }
            }

            // OrderBy is stable. Equal specificity retains profile and manifest declaration order.
            foreach (var chain in _chains.Values)
            {
                var candidates = chain.OrderBy(w => w.Score).ToArray();
                chain.Clear();
                foreach (var candidate in candidates)
                {
                    var rule = candidate.Rule;
                    if (rule.merge)
                    {
                        // Only patch a compatible existing rule.
                        if (rule.patch != null && chain.Count > 0 && chain[^1].Rule is { disable: false } current)
                        {
                            var original = chain[^1];
                            chain[^1] = new Winner(original.Pack, rule.patch(current), candidate.Score, candidate.Pack.Target.Id);
                        }
                        continue;
                    }
                    if (!rule.append || (chain.Count > 0 && !chain[^1].Enabled))
                    {
                        chain.Clear();
                    }
                    chain.Add(rule.authored ? new Winner(candidate.Pack, null, candidate.Score) : candidate);
                }
            }
        }
    }
}
