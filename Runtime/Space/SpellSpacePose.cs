using FixedMathSharp;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>单位在技能坐标系里的姿态。划分用位置和半径，朝向不参与格子。</summary>
    public struct SpellSpacePose : IComponentData
    {
        /// <summary>定点数位置。写入划分时会夹到世界边界内。</summary>
        public Vector3d Position;

        /// <summary>朝向。移动不会改它。</summary>
        public Vector3d Facing;

        /// <summary>体量半径。包围盒三边都是半径的两倍。</summary>
        public Fixed64 Radius;
    }

    /// <summary>直线走向一个目标。没有目标时 <see cref="Active" /> 为 0。</summary>
    internal struct SpellSpaceMove : IComponentData
    {
        /// <summary>1 表示这一帧要朝 <see cref="Target" /> 移动。</summary>
        public byte Active;

        /// <summary>目标位置。</summary>
        public Vector3d Target;

        /// <summary>每个逻辑帧的位移距离。</summary>
        public Fixed64 Speed;
    }
}
