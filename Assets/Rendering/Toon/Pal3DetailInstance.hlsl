// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

struct InstanceData
{
    float4 x;
    float4 y;
    float4 z;
    float4 style;
};

StructuredBuffer<InstanceData> _DetailInstances;
StructuredBuffer<uint> _VisibleIndices;
int _InstanceOffset;

InstanceData VisibleInstance(uint id)
{
    return _DetailInstances[_VisibleIndices[id + _InstanceOffset]];
}
