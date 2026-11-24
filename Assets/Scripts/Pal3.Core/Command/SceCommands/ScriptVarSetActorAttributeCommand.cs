// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(40, "读取角色当前属性，参数：变量、角色、属性类型")]
    public sealed class ScriptVarSetActorAttributeCommand : ICommand
    {
        public ScriptVarSetActorAttributeCommand(ushort variable, int actorId, int attributeType)
        {
            Variable = variable;
            ActorId = actorId;
            AttributeType = attributeType;
        }

        [SceUserVariable]
        public ushort Variable
        {
            get;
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
    }
}
