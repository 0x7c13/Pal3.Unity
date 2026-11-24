// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Command.Extensions
{
    using Core.Command;

    [AvailableInConsole]
    public sealed class SceneSaveGlobalObjectAnimationCompletedCommand : ICommand
    {
        public SceneSaveGlobalObjectAnimationCompletedCommand(string cityName, string sceneName, int objectId, bool completed)
        {
            CityName = cityName;
            SceneName = sceneName;
            ObjectId = objectId;
            Completed = completed;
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

        public bool Completed
        {
            get;
        }
    }
}
#endif
