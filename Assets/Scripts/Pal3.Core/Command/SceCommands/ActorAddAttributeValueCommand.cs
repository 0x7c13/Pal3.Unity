// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(45, "增加角色当前属性值")]
    public sealed class ActorAddAttributeValueCommand : ICommand
    {
        public ActorAddAttributeValueCommand(int actorId, int attributeType, int value)
        {
            ActorId = actorId;
            AttributeType = attributeType;
            Value = value;
        }

        [SceActorId]
        public int ActorId
        {
            get; set;
        }

        public int AttributeType
        {
            get;
        }

        public int Value
        {
            get;
        }
    }
}
