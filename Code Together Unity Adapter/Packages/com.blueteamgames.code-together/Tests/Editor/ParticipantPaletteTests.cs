using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class ParticipantPaletteTests
    {
        [Test]
        public void PaletteHasThirtyFiveDistinctOpaqueColors()
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            HashSet<Color32> colors = new HashSet<Color32>();
            Assert.That(ParticipantPalette.Presets.Length, Is.EqualTo(35));

            for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
            {
                var preset = ParticipantPalette.Presets[i];
                Assert.That(names.Add(preset.Name), Is.True, preset.Name);
                Assert.That(colors.Add(preset.Color), Is.True, preset.Name);
                Assert.That(preset.Color.a, Is.EqualTo(255), preset.Name);
            }
        }

        [Test]
        public void PaletteIncludesAllRequestedColors()
        {
            string[] expected = { "White", "Black", "Royal Blue", "Cyan", "Red", "Crimson Red", "Forest Green", "Neon Green",
                "Royal Purple", "Light Purple", "Pink", "Orange", "Brown", "Yellow", "Gold", "Teal" };
            string[] names = Array.ConvertAll(ParticipantPalette.Presets, preset => preset.Name);

            for (int i = 0; i < expected.Length; i++)
                Assert.That(names, Does.Contain(expected[i]));
        }

        [Test]
        public void EachFamilyGoesFromDarkToLightAndNeutralsComeLast()
        {
            var presets = ParticipantPalette.Presets;
            string[] rows = { "Blues", "Reds", "Greens", "Yellows", "Purples", "Oranges", "Neutrals" };
            double previous = -1;
            for (int i = 0; i < presets.Length; i++)
            {
                var preset = presets[i];
                Assert.That(preset.Family, Is.EqualTo(rows[i / 5]), preset.Name);
                if (i % 5 == 0)
                    previous = -1;

                Color32 color = preset.Color;
                double luminance = 0.2126 * LinearChannel(color.r) + 0.7152 * LinearChannel(color.g) + 0.0722 * LinearChannel(color.b);
                Assert.That(luminance, Is.GreaterThan(previous), preset.Name);
                previous = luminance;
            }

            Assert.That(presets[presets.Length - 5].Name, Is.EqualTo("Black"));
            Assert.That(presets[presets.Length - 4].Name, Is.EqualTo("Dark Gray"));
            Assert.That(presets[presets.Length - 4].Color, Is.EqualTo(new Color32(64, 64, 64, 255)));
            Assert.That(presets[presets.Length - 3].Name, Is.EqualTo("Gray"));
            Assert.That(presets[presets.Length - 3].Color, Is.EqualTo(new Color32(128, 128, 128, 255)));
            Assert.That(presets[presets.Length - 2].Name, Is.EqualTo("Light Gray"));
            Assert.That(presets[presets.Length - 2].Color, Is.EqualTo(new Color32(192, 192, 192, 255)));
            Assert.That(presets[presets.Length - 1].Name, Is.EqualTo("White"));
        }

        private static double LinearChannel(byte value)
        {
            double normalized = value / 255d;
            return normalized <= 0.04045 ? normalized / 12.92 : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }
    }
}
