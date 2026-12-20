// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using System;
    using System.Collections.Generic;

    public static class DialogueTextProcessor
    {
        internal static int SpeakerEnd(string text)
        {
            int end = text.IndexOf('\n');
            if (end <= 0)
                return -1;
            ReadOnlySpan<char> name = text.AsSpan(0, end).TrimEnd();
            return name.Length > 1 && name[^1] is '：' or ':' ? end : -1;
        }

        public static IEnumerable<string> GetSubDialoguesAsync(string text)
        {
            text = text.TrimEnd('\n');
            int body = SpeakerEnd(text) + 1;
            int linesPerPage = body == 0 ? 3 : 2;
            int start = body;
            for (int i = body, lines = 1; i < text.Length; i++)
            {
                if (text[i] != '\n')
                    continue;
                lines++;
                if (lines <= linesPerPage)
                    continue;
                yield return text[..body] + text[start..i];
                start = i + 1;
                lines = 1;
            }
            yield return start == body ? text : text[..body] + text[start..];
        }

        /// <summary>
        /// Returns the display text with information text color used by TextMeshProUGUI.
        /// </summary>
        /// <param name="text">The input text.</param>
        /// <param name="informationTextColorHex">The hex code for the information text color.</param>
        /// <returns>The formatted text with information text color.</returns>
        public static string GetDisplayText(string text, string informationTextColorHex)
        {
            string formattedText = text.Replace("\\n", "\n");

            return ReplaceStringInTextWithPatternForEachChar(formattedText,
                "\\i", "\\r",
                $"<color={informationTextColorHex}>", "</color>");
        }

        /// <summary>
        /// Returns the display text for a given selection text. Removes any numbering or
        /// punctuation at the beginning or end of the selection text.
        /// </summary>
        /// <param name="selectionText">The selection text to process.</param>
        /// <returns>The display text for the selection string.</returns>
        public static string GetSelectionDisplayText(string selectionText)
        {
            if (selectionText.EndsWith("；") || selectionText.EndsWith("。")) selectionText = selectionText[..^1];

            if (selectionText.Contains('.'))
            {
                string numberStr = selectionText[..selectionText.IndexOf('.')];
                if (int.TryParse(numberStr, out _))
                {
                    return selectionText[(selectionText.IndexOf('.') + 1)..];
                }
            }

            if (selectionText.Contains('、'))
            {
                string numberStr = selectionText[..selectionText.IndexOf('、')];
                if (int.TryParse(numberStr, out _))
                {
                    return selectionText[(selectionText.IndexOf('、') + 1)..];
                }
            }

            // I don't think there will be more than 20 options, so let's start with 20
            for (int i = 20; i >= 0; i--)
            {
                string intStr = i.ToString();
                if (selectionText.StartsWith(intStr) && !string.Equals(selectionText, intStr))
                {
                    return selectionText[intStr.Length..];
                }
            }

            return selectionText;
        }

        /// <summary>
        /// Replaces each character in a substring of the input string that is enclosed by a start pattern and an end pattern with a new pattern.
        /// </summary>
        /// <param name="text">The input string to process.</param>
        /// <param name="startPattern">The start pattern that marks the beginning of the substring to process.</param>
        /// <param name="endPattern">The end pattern that marks the end of the substring to process.</param>
        /// <param name="charStartPattern">The pattern to insert before each character in the substring.</param>
        /// <param name="charEndPattern">The pattern to insert after each character in the substring.</param>
        /// <returns>The processed string.</returns>
        private static string ReplaceStringInTextWithPatternForEachChar(string text,
            string startPattern,
            string endPattern,
            string charStartPattern,
            string charEndPattern)
        {
            string newStr = string.Empty;

            int currentIndex = 0;
            int startOfInformation = text.IndexOf(startPattern, StringComparison.Ordinal);
            while (startOfInformation != -1)
            {
                int endOfInformation = text.IndexOf(endPattern, startOfInformation, StringComparison.Ordinal);

                newStr += text.Substring(currentIndex, startOfInformation - currentIndex);

                foreach (char ch in text.Substring(
                             startOfInformation + startPattern.Length,
                             endOfInformation - startOfInformation - startPattern.Length))
                {
                    // A page break must never split a TMP color tag from its closing tag.
                    newStr += ch == '\n' ? "\n" : $"{charStartPattern}{ch}{charEndPattern}";
                }

                currentIndex = endOfInformation + endPattern.Length;
                startOfInformation = text.IndexOf(
                    startPattern, currentIndex, StringComparison.Ordinal);
            }

            newStr += text.Substring(currentIndex, text.Length - currentIndex);

            return newStr;
        }
    }
}