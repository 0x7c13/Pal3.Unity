// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Trading
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text.RegularExpressions;
    using Data;
    using Engine.Logging;

    internal sealed class ServiceScript
    {
        private static readonly Regex Fields = new(
            @"^[ \t]*(?:"
            + @"(?<section>FIVE|SIX|SEVEN|EIGHT|NINE|Equip|Prop|#)[ \t]*\r?$|"
            + @"(?<key>[a-zA-Z][a-zA-Z_0-9]*)[ \t]*\$(?<value>[^&]*)&)",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private readonly Dictionary<string, string> _fields = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<int> _stock = new();

#if PAL3
        internal const int FirstDiscount = 5;
        internal const int LastDiscount = 9;

        private static readonly string[] DiscountSections = { "FIVE", "SIX", "SEVEN", "EIGHT", "NINE" };
        private readonly Dictionary<string, string>[] _discountFields = new Dictionary<string, string>[DiscountSections.Length];
#endif
        private readonly HashSet<int> _equipmentStock = new();

        private ServiceScript(string text)
        {
            var uniqueStock = new HashSet<int>();
            string section = null;
#if PAL3
            Dictionary<string, string> discount = null;
#endif
            foreach (Match match in Fields.Matches(text))
            {
                if (match.Groups["section"].Success)
                {
                    section = match.Groups["section"].Value;
#if PAL3
                    int discountIndex = Array.IndexOf(DiscountSections, section);
                    discount = discountIndex >= 0
                        ? _discountFields[discountIndex] ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        : null;
#endif
                    continue;
                }
                string key = match.Groups["key"].Value;
                string value = match.Groups["value"].Value.Trim();
#if PAL3
                if (discount != null)
                {
                    discount[key] = value;
                    continue;
                }
#endif
                if (string.Equals(key, "Item_ID", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int item) &&
                        item > 0)
                    {
                        if (uniqueStock.Add(item))
                            _stock.Add(item);
                        if (section == "Equip")
                            _equipmentStock.Add(item);
                    }
                }
                else
                {
                    _fields[key] = value;
                }
            }
        }

        internal string Name => Get("M_Name");

        internal IReadOnlyList<int> Stock => _stock;

        internal bool HasWeaponShopTabs => _equipmentStock.Count > 0 && _equipmentStock.Count < _stock.Count &&
            TryGetNumber("ST", out int type) && type == 1;

        internal bool SellsEquipment(int itemId) => _equipmentStock.Contains(itemId);

        internal uint TalkScript => TryGetNumber("M_ID", out int id) && id > 0 ? (uint)id : 0;

        internal string Get(string key) => _fields.GetValueOrDefault(key, string.Empty).Replace("\\n", "\n");

        internal bool TryGetNumber(string key, out int number) =>
            int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);

#if PAL3
        internal bool AllowsBargaining => TryGetNumber("DK", out int enabled) && enabled > 0;

        internal int Patience => TryGetNumber("Patience", out int patience) ? patience : 0;

        internal string GetDiscountField(int fold, string key) =>
            _discountFields[fold - FirstDiscount]?.GetValueOrDefault(key, string.Empty).Replace("\\n", "\n") ?? string.Empty;

        internal float GetDiscountProbability(int fold, string key) =>
            float.TryParse(GetDiscountField(fold, key), NumberStyles.Float, CultureInfo.InvariantCulture,
                out float probability) ? probability : 0f;
#endif

        internal static ServiceScript Read(GameResourceProvider resources, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || !name.StartsWith("DealScript\\", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("..") || name.Contains(':') || !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            try
            {
                return new ServiceScript(resources.ReadBaseDataText(name));
            }
            catch (Exception exception) when (exception is IOException or ArgumentException)
            {
                EngineLogger.LogWarning($"Unable to open service script {name}: {exception.Message}");
                return null;
            }
        }
    }
}
