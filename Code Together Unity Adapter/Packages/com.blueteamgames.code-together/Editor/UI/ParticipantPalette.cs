using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal static class ParticipantPalette
    {
        internal const string DefaultName = "Light Purple";

        internal static readonly (string Name, Color32 Color, string Family)[] Presets =
        {
            ("Navy", new Color32(31, 51, 105, 255), "Blues"),
            ("Royal Blue", new Color32(65, 105, 225, 255), "Blues"),
            ("Teal", new Color32(0, 128, 128, 255), "Blues"),
            ("Sky Blue", new Color32(106, 180, 255, 255), "Blues"),
            ("Cyan", new Color32(0, 220, 244, 255), "Blues"),
            ("Maroon", new Color32(105, 24, 49, 255), "Reds"),
            ("Crimson Red", new Color32(170, 24, 64, 255), "Reds"),
            ("Red", new Color32(238, 49, 52, 255), "Reds"),
            ("Pink", new Color32(255, 107, 180, 255), "Reds"),
            ("Rose", new Color32(239, 127, 151, 255), "Reds"),
            ("Forest Green", new Color32(34, 139, 34, 255), "Greens"),
            ("Emerald", new Color32(25, 177, 108, 255), "Greens"),
            ("Turquoise", new Color32(48, 201, 177, 255), "Greens"),
            ("Mint", new Color32(143, 240, 192, 255), "Greens"),
            ("Neon Green", new Color32(57, 255, 20, 255), "Greens"),
            ("Gold", new Color32(197, 150, 16, 255), "Yellows"),
            ("Amber", new Color32(238, 163, 35, 255), "Yellows"),
            ("Lime", new Color32(177, 217, 43, 255), "Yellows"),
            ("Yellow", new Color32(255, 230, 53, 255), "Yellows"),
            ("Lemon", new Color32(255, 252, 157, 255), "Yellows"),
            ("Royal Purple", new Color32(120, 81, 169, 255), "Purples"),
            ("Violet", new Color32(133, 72, 239, 255), "Purples"),
            ("Magenta", new Color32(218, 48, 177, 255), "Purples"),
            ("Light Purple", new Color32(173, 128, 245, 255), "Purples"),
            ("Lavender", new Color32(216, 189, 252, 255), "Purples"),
            ("Brown", new Color32(115, 65, 41, 255), "Oranges"),
            ("Tan", new Color32(196, 144, 99, 255), "Oranges"),
            ("Coral", new Color32(255, 126, 108, 255), "Oranges"),
            ("Orange", new Color32(255, 132, 26, 255), "Oranges"),
            ("Peach", new Color32(255, 179, 131, 255), "Oranges"),
            ("Black", new Color32(0, 0, 0, 255), "Neutrals"),
            ("Dark Gray", new Color32(64, 64, 64, 255), "Neutrals"),
            ("Gray", new Color32(128, 128, 128, 255), "Neutrals"),
            ("Light Gray", new Color32(192, 192, 192, 255), "Neutrals"),
            ("White", new Color32(255, 255, 255, 255), "Neutrals"),
        };
    }
}
