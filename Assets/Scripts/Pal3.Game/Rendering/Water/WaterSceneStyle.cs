// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using UnityEngine;

    // Resolve once from the loaded SCN address. A POL model can be shared by day and night scenes.
    internal readonly struct WaterSceneStyle
    {
        internal enum Body
        {
            Pond,
            Stream,
            River,
            Lake,
            Sea,
            Cavern,
            UndergroundCanal,
            Marsh,
        }

        private readonly Body _body;
        private readonly Color _pigment;
        private readonly Color _sun;
        private readonly float _motion;
        private readonly bool _night;
        private readonly Vector4 _bow;
        private readonly (Color Water, Color Sky)? _localColors;
        internal readonly bool IsSailingCourse;

        private WaterSceneStyle(Body body, int rgb, float motion, Color sun, bool night, Vector4 bow = default, bool sailing = false,
            (Color Water, Color Sky)? localColors = null)
        {
            _body = body;
            _pigment = Rgb(rgb);
            _sun = sun;
            _motion = motion;
            _night = night;
            _bow = bow;
            _localColors = localColors;
            IsSailingCourse = sailing;
        }

        private static Color Rgb(int rgb) =>
            new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        internal static WaterSceneStyle Resolve((string City, string Scene) address, Color sun, bool night, bool indoors)
        {
            string city = address.City?.ToLowerInvariant();
            string room = address.Scene?.ToLowerInvariant();
#if PAL3
            // Q17 is a stationary set. The projecting foredeck faces world +X.
            // Store the bow position and unit heading in XZ, independent of camera yaw.
            if ((city, room) == ("q17", "q17"))
            {
                return new WaterSceneStyle(Body.Sea, 0x00649A, 0.96f, sun, night, new Vector4(23f, -0.58f, 1f, 0f));
            }
#endif
            // Water polygons frequently extend far under the landscape. Use location first,
            // then refine isolated pools by actual surface area, never by camera distance.
            (Body kind, int tint, float motion) = (city, room) switch
            {
#if PAL3
                ("m01", "1") => (Body.Lake, 0x389F92, 0.86f),     // 璧山
                ("m01", _) => (Body.Cavern, 0x386D72, 0.70f),
                ("m03", _) => (Body.River, 0x779577, 1.15f),      // 大渡口
                ("m04", _) => (Body.River, 0x698F84, 1.28f),
                ("m05", "1") => (Body.Sea, 0x227C95, 0.95f),
                ("m05", "2") => (Body.Sea, 0x225884, 1.14f),
                ("m05", _) => (Body.Sea, 0x216C9C, 1.05f),
                ("m06", "1") => (Body.Sea, 0x298FAD, 0.91f),      // 蓬莱码头
                ("m06", _) => (Body.Cavern, 0x347F91, 0.84f),
                ("m09", _) => (Body.UndergroundCanal, 0x002675, 0.64f), // 霹雳堂
                ("m10", "3") => (Body.Stream, 0x51AC87, 1.09f),   // 古藤林
                ("m10", _) => (Body.Stream, 0x408F81, 0.88f),
                ("m16", _) => (Body.Pond, 0x7EBEC9, 0.80f),
                ("m18", _) => (Body.Marsh, 0x658358, 0.81f),     // 草海
                ("m19", "4") => (Body.Lake, 0x478BA6, 0.76f),
                ("m19", _) => (Body.Cavern, 0x35678C, 0.90f),
                ("m22", _) => (Body.Lake, 0x83B8CF, 0.57f),
                ("m23", _) => (Body.Lake, 0x376CA1, 0.76f),
                ("m24", _) => (Body.Cavern, 0x415B68, 0.82f),
                ("m26", _) => (Body.Pond, 0x5488A2, 0.78f),
                ("q01", "y" or "ya") => (Body.Pond, 0x6C9B77, 0.78f),
                ("q01", "d") => (Body.River, 0x58958B, 0.94f),
                ("q01", "x" or "xa") => (Body.River, 0x568F76, 1.04f),
                ("q01", _) => (Body.River, 0x619A80, 1.00f),      // 渝州
                ("q02", _) => (Body.River, 0x698E79, 0.78f),
                ("q03", _) => (Body.River, 0x407F91, 1.15f),      // 镇江
                ("q05", _) => (Body.River, 0x448C7D, 0.80f),
                ("q06", _) => (Body.Pond, 0x6A997B, 0.90f),
                ("q07", _) => (Body.Stream, 0x5B9B78, 0.83f),
                ("q09", "f" or "fa") => (Body.Pond, 0x558C70, 0.84f),
                ("q09", _) => (Body.Lake, 0x408C9D, 1.00f),
                ("q10", _) => (Body.Pond, 0x85BAD4, 0.92f),
                ("q11", _) => (Body.Pond, 0x73A366, 0.65f),
                ("q12", _) => (Body.River, 0x53897D, 0.81f),
                ("q13", _) => (Body.River, 0x44606B, 0.77f),
                ("q15", _) => (Body.Stream, 0x7DA8B8, 0.76f),
                ("q16", _) => (Body.Sea, 0x3095A4, 0.84f),
#elif PAL3A
                ("m01", _) => (Body.Stream, 0x4A98A0, 0.96f),
                ("m03", _) => (Body.Stream, 0x49AD84, 0.87f),    // 绿萝嶂
                ("m05", _) => (Body.Cavern, 0x5B6488, 0.80f),
                ("m06", _) => (Body.River, 0x5F9898, 1.12f),
                ("m07", "1") => (Body.Cavern, 0x00896D, 0.80f), // 阳名百纳
                ("m07", "2") => (Body.Lake, 0x007A91, 0.81f),
                ("m07", "3") => (Body.Pond, 0x00A89D, 0.85f),
                ("m12", "1") => (Body.Pond, 0x008D88, 0.84f), // 太阳华池
                ("m12", "2") => (Body.Lake, 0x007D89, 0.88f),
                ("m12", "3") => (Body.Pond, 0x009D9F, 0.73f),
                ("m08", _) => (Body.Stream, 0x44A398, 1.10f),    // 双溪
                ("m14", _) => (Body.Lake, 0x277F8A, 0.80f),
                ("m16", _) => (Body.Pond, 0x708E7F, 0.82f),
                ("m17", _) => (Body.Marsh, 0x4E8075, 0.95f),
                ("m19", _) => (Body.Cavern, 0x545B82, 0.95f),
                ("q01", _) => (Body.River, 0x448C7D, 0.80f),     // 唐家堡
                ("q02", _) => (Body.Pond, 0x61979F, 0.70f),
                ("q03", _) => (Body.Stream, 0x62B69A, 0.88f),
                ("q04", "n" or "ny") => (Body.Cavern, 0x564E75, 0.90f),
                ("q04", _) => (Body.Lake, 0x4C617E, 0.87f),
                ("q06", _) => (Body.River, 0x558785, 0.75f),
                ("q09", "d") => (Body.River, 0x58958B, 0.94f),
                ("q09", "x") => (Body.River, 0x568F76, 1.04f),
                ("q09", _) => (Body.River, 0x619A80, 1.00f),
                ("q10", _) => (Body.River, 0x548574, 0.98f),
#endif
                _ => indoors ? (Body.Pond, 0x5E887F, 0.64f) : (Body.Lake, 0x4D948D, 1f),
            };
#if PAL3
            // The five sailing courses have abrupt submerged shelves under the open channel.
            bool sailing = (city, room) is ("m04", "1" or "2") or ("m05", "1" or "2" or "3");
#elif PAL3A
            bool sailing = false;
#endif
            // Unaddressed previews supply their own palette. Keep the dedicated ship,
            // sailing and underground colors independent of the outdoor lighting.
            (Color Water, Color Sky)? localColors = null;
            if (!string.IsNullOrEmpty(city) && !sailing && kind != Body.UndergroundCanal)
            {
                Color pigment = Rgb(tint);
                localColors = (city, room) switch
                {
#if PAL3
                    ("q01", "b") when !night => (Rgb(0x547D67), Rgb(0xBECBB2)),
                    ("q01", "ba") => (Rgb(0x2A5053), Rgb(0x758F9F)),
                    ("m01", "1") => (Rgb(0x459D7B), Rgb(0xBFDCD2)),
                    ("m03", "1") => (Rgb(0x897F50), Rgb(0xD7D0AC)),
                    ("m10", "3") => (Rgb(0x438462), Rgb(0xC8DDBE)),
                    ("m18", "1") => (Rgb(0x848043), Rgb(0xCEC6A7)),
#elif PAL3A
                    ("m03", "1") => (Rgb(0x52975D), Rgb(0xC8DEB8)),
                    ("m08", "1") => (Rgb(0x3D967D), Rgb(0xC4DED1)),
#endif
                    _ when night => (Color.Lerp(pigment, Rgb(0x102A42), 0.6f), Rgb(0x758F9F)),
                    _ when kind == Body.Cavern => (pigment, Color.Lerp(pigment, Rgb(0x6996C3), 0.42f)),
                    _ => (pigment, Color.Lerp(pigment, Rgb(0xE7E9DE), 0.75f)),
                };
            }
            return new WaterSceneStyle(kind, tint, motion, sun, night, sailing: sailing, localColors: localColors);
        }

        internal WaterLook ForSurface(Color original, float area, bool opaque = false)
        {
            bool enclosed = _body is Body.Cavern or Body.UndergroundCanal;
            Body kind = area is > 0f and < 1500f && !enclosed && !IsSailingCourse ? Body.Pond : _body;
            // Wave frequency in world space, phase speed, slope, long swell.
            Vector4 waves = kind switch
            {
                Body.Pond => new(1.14f, 0.37f, 0.68f, 0.14f),
                Body.Stream => new(1.34f, 1.25f, 0.69f, 0.18f),
                Body.River => new(0.95f, 0.94f, 0.94f, 0.58f),
                Body.Lake => new(0.77f, 0.62f, 0.74f, 0.40f),
                Body.Sea => new(0.61f, 1.11f, 1.22f, 1.45f),
                Body.Marsh => new(1.23f, 0.27f, 0.28f, 0.08f),
                _ => new(1.05f, 0.45f, 0.39f, 0.16f),
            };
            // Foam, highlights, depth absorption, caustics.
            Vector4 effects = kind switch
            {
                Body.Pond => new(0.54f, 0.92f, 0.78f, 1.10f),
                Body.Stream => new(1.17f, 1.00f, 0.44f, 1.06f),
                Body.River => new(0.83f, 1.00f, 0.96f, 0.94f),
                Body.Lake => new(0.56f, 0.89f, 0.82f, 0.91f),
                Body.Sea => new(1.43f, 1.04f, 1.26f, 0.76f),
                Body.Marsh => new(0.12f, 0.52f, 1.39f, 0.36f),
                _ => new(0.34f, 0.46f, 1.05f, 0.49f),
            };
            waves.y *= _motion * (_night ? 0.76f : 1f);

            // Keep the sky independent of the bank tint. Its reflection covers much of the
            // surface at grazing angles, where mixing in the same pigment twice flattens it.
            Color clear = Rgb(kind switch
            {
                Body.Pond => 0x02869E,
                Body.Stream => 0x009D93,
                Body.River => 0x007B87,
                Body.Lake => 0x006D97,
                Body.Sea => 0x005E9C,
                Body.Marsh => 0x107967,
                _ => 0x155E83,
            });
            Color water = Color.Lerp(Color.Lerp(clear, original, 0.23f), _pigment, 0.16f);
            Color sky = Color.Lerp(Rgb(0x92CCFF), _sun, 0.12f);
            if (IsSailingCourse)
            {
                // The river and ocean share the same hull wake but have distinct open-water pigments.
                water = kind == Body.River ? Rgb(0x10876D) : Rgb(0x004E94);
                sky = kind == Body.River ? Rgb(0x78D4C5) : Rgb(0x67BEF2);
            }
            else if (_bow != Vector4.zero)
            {
                water = _pigment;
                sky = Rgb(0x54C2E9);
                waves.x = 0.53f;
                waves.z = 1.06f;
                waves.w = 1.72f;
            }
            else if (kind == Body.UndergroundCanal)
            {
                // The flooded stone channels have no open sky. Keep the original deep blue
                // even when the water texture is missing or the surrounding lamps are warm.
                water = _pigment;
                sky = Rgb(0x10377C);
            }
            else if (kind == Body.Cavern)
            {
                sky = Color.Lerp(water, Rgb(0x6996C3), 0.42f);
            }
            if (opaque && !IsSailingCourse && _bow == Vector4.zero)
            {
                // These luminous pools have no bottom mesh to supply their original jade hue.
                water = _pigment;
                sky = Color.Lerp(water, Rgb(0x80E5E2), 0.36f);
            }
            if (_night)
            {
                water = Color.Lerp(water, Rgb(0x052359), 0.56f);
                sky = Color.Lerp(sky, Rgb(0x4467AA), 0.80f);
                waves.z *= 0.80f;
                effects.y *= 0.65f;
                effects.w *= 0.32f;
            }
            if (!opaque && _localColors is { } colors)
            {
                const float localWeight = 0.65f;
                water = Color.Lerp(water, colors.Water, localWeight);
                sky = Color.Lerp(sky, colors.Sky, localWeight);
            }
            return new WaterLook(kind, water, sky, waves, effects, _bow, opaque || IsSailingCourse, IsSailingCourse);
        }
    }

    internal readonly struct WaterLook
    {
        internal readonly WaterSceneStyle.Body Kind;
        internal readonly Color Water;
        internal readonly Color Sky;
        internal readonly Vector4 Waves;
        internal readonly Vector4 Effects;
        internal readonly Vector4 Bow;
        internal readonly bool Opaque;
        internal readonly bool Sailing;

        internal WaterLook(WaterSceneStyle.Body kind, Color water, Color sky, Vector4 waves, Vector4 effects, Vector4 bow, bool opaque, bool sailing)
        {
            Kind = kind;
            Water = water;
            Sky = sky;
            Waves = waves;
            Effects = effects;
            Bow = bow;
            Opaque = opaque;
            Sailing = sailing;
        }
    }
}
