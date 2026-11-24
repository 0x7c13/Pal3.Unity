// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Command.Extensions
{
    using Core.Command;

    [AvailableInConsole]
    public sealed class SceneSaveGlobalObjectRotationCommand : ICommand
    {
        public SceneSaveGlobalObjectRotationCommand(string cityName, string sceneName, int objectId, float xRotation, float yRotation, float zRotation)
        {
            CityName = cityName;
            SceneName = sceneName;
            ObjectId = objectId;
            XRotation = xRotation;
            YRotation = yRotation;
            ZRotation = zRotation;
        }

        public string CityName
        {
            get;
        }

        public string SceneName
        {
            get;
        }

        public int ObjectId
        {
            get;
        }

        public float XRotation
        {
            get;
        }

        public float YRotation
        {
            get;
        }

        public float ZRotation
        {
            get;
        }
    }
}
#endif
