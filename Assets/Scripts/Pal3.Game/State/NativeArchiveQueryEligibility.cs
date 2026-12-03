// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3 || PAL3A
namespace Pal3.Game.State
{
    using System;
    using Core.DataReader.Scn;

    // A SceneObj::IfNeedSave 42FFF9..4300C0. This tests current Info for a
    // new SaveScene publication; existing archived records are not filtered.
    internal static class NativeArchiveQueryEligibility
    {
        // P SceneObj::IfNeedSave, sceneobj.cpp4441..4472. The caller
        // samples the actual current scene, including the m22/4 exception.
        internal static bool IsEligible(ScnObjectInfo info, ScnSceneInfo scene)
        {
#if PAL3
            if (info.ScriptActivated != 0 || info.ScriptMoved != 0)
                return true;
            int type = (int)info.Type;
            if ((uint)type > byte.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(info), "The native scene object type is a byte.");
            switch (type)
            {
                case 0:
                    return NativeArchiveQueryNames.Matches(scene.CityName, "m22") &&
                        NativeArchiveQueryNames.Matches(scene.SceneName, "4");
                case 1:
                case 2:
                case 3:
                case 13:
                case 14:
                case 15:
                case 18:
                case 21:
                case 25:
                case 27:
                case 42:
                case 43:
                    return false;
                case 17:
                    if (info.Parameters == null || info.Parameters.Length <= 1)
                        throw new ArgumentException("PAL3's integer p1 is missing.", nameof(info));
                    return info.Parameters[1] == 1;
                default:
                    return true;
            }
#elif PAL3A
            return IsEligible(info);
#endif
        }

#if PAL3A
        internal static bool IsEligible(ScnObjectInfo info)
        {
            // The original reads the complete DWORD before any other field.
            if (info.ScriptMoved != 0)
                return true;

            int type = (int)info.Type;
            if ((uint)type > byte.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(info), "The native scene object type is a byte.");

            switch (type)
            {
                case 0:
                    // SCN readers decode the native char[32]. An absent/empty
                    // managed name has no leading '+', like an empty C name.
                    if (string.IsNullOrEmpty(info.Name) || info.Name[0] != '+' || info.EffectModelType != 1)
                        return true;
                    return Parameter(info, 2) > 0f;

                case 6:
                    return Parameter(info, 4) > 0f;

                case 14:
                case 15:
                case 18:
                case 21:
                case 25:
                case 43:
                    float nonzero = Parameter(info, 1);
                    // FCOMP/FNSTSW/SAHF then JNE: unordered sets ZF=1.
                    return !float.IsNaN(nonzero) && nonzero != 0f;

                case 17:
                    float one = Parameter(info, 1);
                    // The same ZF test returns true for unordered, unlike ==.
                    return float.IsNaN(one) || one == 1f;

                case 38:
                    return Parameter(info, 2) > 0f;

                case 42:
                    return false;

                default:
                    return true;
            }
        }

        private static float Parameter(ScnObjectInfo info, int index)
        {
            // Raw singles are authoritative whenever present. Never replace a
            // malformed raw array with its rounded integer view. Validate only
            // the parameter that the native branch actually reads.
            if (info.RawParameters != null)
            {
                if (index >= info.RawParameters.Length)
                    throw new ArgumentException("The raw scene object parameters are incomplete.", nameof(info));
            }
            else if (info.Parameters == null || index >= info.Parameters.Length)
            {
                throw new ArgumentException("The scene object parameters are missing or incomplete.", nameof(info));
            }
            return info.GetParameterValue(index);
        }
#endif
    }
}
#endif
