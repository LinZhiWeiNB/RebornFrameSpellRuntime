using System;
using System.Collections.Generic;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>法术实例如何进入时间轴。</summary>
    public enum SpellActivation : byte
    {
        /// <summary>未设置，配置中不得使用。</summary>
        None = 0,

        /// <summary>由施法请求创建，持续帧数走完或取消后结束。</summary>
        Active = 1,

        /// <summary>由授予请求挂到单位上，直到收回。</summary>
        Passive = 2
    }

    /// <summary>一条事件在什么时候就绪。</summary>
    public enum SpellEventTrigger : byte
    {
        /// <summary>未设置，配置中不得使用。</summary>
        None = 0,

        /// <summary>实例出现的那一帧。</summary>
        OnStart = 1,

        /// <summary>已走帧数等于指定绝对帧。</summary>
        Frame = 2,

        /// <summary>从实例出现起每指定帧数一次。出现那一帧不触发。</summary>
        EveryFrames = 3,

        /// <summary>实例存活且本帧收到匹配信号。</summary>
        Signal = 4,

        /// <summary>实例结束时。只写在结束事件上。</summary>
        OnEnd = 5
    }

    /// <summary>实例结束的原因。</summary>
    public enum SpellEndReason : byte
    {
        /// <summary>没有结束原因。</summary>
        None = 0,

        /// <summary>主动法术走完持续帧数，或持续 0 帧的开始帧结束。</summary>
        Completed = 1,

        /// <summary>施法被取消。</summary>
        Cancelled = 2,

        /// <summary>被动被收回。</summary>
        Revoked = 3,

        /// <summary>施法被打断。</summary>
        Interrupted = 4
    }

    /// <summary>一次法术更新发布的结果种类。</summary>
    public enum SpellResolvedEventKind : byte
    {
        /// <summary>实例已经创建。</summary>
        Started = 1,

        /// <summary>事件已经向目标提交 Buff。</summary>
        EventApplied = 2,

        /// <summary>持有者条件失败，或没有收集到目标。</summary>
        EventSkipped = 3,

        /// <summary>实例已经结束。</summary>
        Ended = 4,

        /// <summary>施法或授予被拒绝。</summary>
        StartRejected = 5,

        /// <summary>取消或收回被拒绝。</summary>
        EndRejected = 6
    }

    /// <summary>
    ///     一次法术更新发布的结果。只在事件消费窗口内有效。
    /// </summary>
    public struct SpellResolvedEvent : IBufferElementData
    {
        /// <summary>引起这次结果的请求。自动帧推进时为 0。</summary>
        public ulong RequestId;

        /// <summary>法术实例 ID。拒绝创建时为 0。</summary>
        public long InstanceId;

        /// <summary>法术定义。</summary>
        public SpellId SpellId;

        /// <summary>持有者稳定 ID。</summary>
        public ulong OwnerStableId;

        /// <summary>结果种类。</summary>
        public SpellResolvedEventKind Kind;

        /// <summary>时间轴事件序号。结束事件为 <see cref="LibrarySpell.EndEventIndex" />。</summary>
        public int EventIndex;

        /// <summary>结束原因。</summary>
        public SpellEndReason EndReason;

        /// <summary>本次提交 Buff 的目标数量。</summary>
        public int TargetCount;
    }

    /// <summary>构建目录时使用的一条事件。</summary>
    public sealed class SpellEventAuthoring
    {
        /// <summary>要提交的 Buff，按列表顺序入队。</summary>
        public List<BuffId> Buffs = new();

        /// <summary>事件成功提交 Buff 后的冷却帧数。0 表示没有冷却。</summary>
        public int CooldownFrames;

        /// <summary>
        ///     绝对帧或周期间隔。Frame 使用绝对帧，EveryFrames 使用间隔，其余触发必须为 0。
        /// </summary>
        public int Frame;

        /// <summary>
        ///     收集时的层级匹配。None 表示向下匹配。
        /// </summary>
        public TagMatch Match;

        /// <summary>
        ///     收集时是否跳过施法标记核对。0 核对这次施法 ID，1 不核对。
        /// </summary>
        public int IgnoreCastMask;

        /// <summary>信号触发监听的信号。其余触发必须为 0。</summary>
        public BuffSignalId SignalId;

        /// <summary>
        ///     扫描到单位时立刻计算的公式。目标是这个单位，来源是施法者。空公式直接收入。
        ///     结果大于 0 才收入目标队列，公式无法运行时视为假。
        /// </summary>
        public string TargetCondition = string.Empty;

        /// <summary>
        ///     扫描时先看的 Tag。单位命中其中任一 Tag，再用公式决定是否收入目标队列。
        /// </summary>
        public List<TagId> Tags = new();

        /// <summary>就绪方式。</summary>
        public SpellEventTrigger Trigger;
    }

    /// <summary>
    ///     构建法术目录的托管描述。只在建目录时使用，不进入模拟热路径。
    /// </summary>
    public sealed class SpellDefinitionData
    {
        /// <summary>
        ///     准入公式。空公式不筛选。结果大于 0 才允许开始。目标和来源都是准备施法的单位。
        /// </summary>
        public string AdmissionCondition = string.Empty;

        /// <summary>主动或被动。</summary>
        public SpellActivation Activation;

        /// <summary>
        ///     冷却步数。没有 <see cref="CooldownEvent" /> 时从施法开始按法术更新递减。
        ///     有冷却帧时，那一帧执行后才开始。被动必须为 0。
        ///     <see cref="CooldownSteps" /> 非空时以公式结果为准。
        /// </summary>
        public int CooldownFrames;

        /// <summary>
        ///     冷却步数公式。空公式使用 <see cref="CooldownFrames" />。
        ///     目标和来源都是施法者。结果截成整数步，小于 0 视为 0。
        /// </summary>
        public string CooldownSteps = string.Empty;

        /// <summary>冷却时钟。空表示按法术更新帧递减。</summary>
        public TagId CooldownClockTag;

        /// <summary>冷却时钟的匹配方式。未设置视为向下。</summary>
        public TagMatch CooldownMatch;

        /// <summary>冷却帧。null 表示沿用施法开始即冷却。</summary>
        public SpellEventAuthoring CooldownEvent;

        /// <summary>打断帧。null 表示打断时不再收集目标。</summary>
        public SpellEventAuthoring InterruptEvent;

        /// <summary>
        ///     主动法术在开始帧之后再自动前进的帧数。0 表示只有开始帧。被动必须为 0。
        /// </summary>
        public int DurationFrames;

        /// <summary>可选的结束事件。null 表示结束时不再收集目标。</summary>
        public SpellEventAuthoring EndEvent;

        /// <summary>按配置顺序执行的时间轴事件。</summary>
        public List<SpellEventAuthoring> Events = new();

        /// <summary>法术定义标识。</summary>
        public SpellId Id;

        /// <summary>按配置顺序播放的表现轨道。</summary>
        public List<SpellPresentationTrackAuthoring> PresentationTracks = new();
    }

    /// <summary>
    ///     技能时间轴上的一次弹道发射。运动数值来自技能帧。
    ///     表现时长来自弹道定义，命中时再按当时的来源和目标结算 Buff。
    /// </summary>
    public sealed class SpellProjectileLaunch
    {
        /// <summary>直线。沿施法者朝向飞行，扫过的半径从起点插到终点。</summary>
        public const byte Linear = 1;

        /// <summary>追踪。只追创建时选中的那个目标。</summary>
        public const byte Homing = 2;

        /// <summary>飞完这段距离后结束。直线用它收束行程，追踪在没有目标时也用它。</summary>
        public float Distance;

        /// <summary>命中后先播命中表现，再进入销毁。</summary>
        public bool DestroyOnHit;

        /// <summary>销毁表现的秒数。0 表示命中流程结束后立刻移除。</summary>
        public float DestroySeconds;

        /// <summary>可被躲避。只对追踪生效。</summary>
        public bool Dodgeable;

        /// <summary>这条发射挂在法术事件列表中的下标。</summary>
        public int EventIndex;

        /// <summary>命中表现的秒数。0 表示命中后立刻回到移动或进入销毁。</summary>
        public float HitSeconds;

        /// <summary>1 直线，2 追踪。</summary>
        public byte Motion = Linear;

        /// <summary>弹道定义。表现轨道从这里取，运动数值不从定义上读。</summary>
        public ulong ProjectileId;

        /// <summary>行程结束时的扫掠半径。</summary>
        public float RadiusEnd = 0.5f;

        /// <summary>出发时的扫掠半径。追踪只用这个半径。</summary>
        public float RadiusStart = 0.5f;

        /// <summary>所属法术。</summary>
        public SpellId Spell;

        /// <summary>每个逻辑帧前进的距离。</summary>
        public float Speed = 1f;

        /// <summary>创建表现的秒数。这段时间不移动，也不做命中判断。</summary>
        public float StartSeconds;

        /// <summary>出生点偏移。技能帧里相对施法者，预览里可以改成世界坐标。</summary>
        public float OffsetX;

        /// <summary>出生点偏移。</summary>
        public float OffsetY;

        /// <summary>出生点偏移。</summary>
        public float OffsetZ;

        /// <summary>为 true 时偏移是世界坐标，不跟随施法者。</summary>
        public bool WorldOffset;
    }

    /// <summary>构建目录时使用的一条表现轨道。</summary>
    public sealed class SpellPresentationTrackAuthoring
    {
        /// <summary>持续秒数。0 表示跟着法术实例，直到实例结束。</summary>
        public float DurationSeconds;

        /// <summary>轨道参数。空数组表示没有参数。</summary>
        public byte[] Parameters = Array.Empty<byte>();

        /// <summary>相对施法开始的延迟秒数。</summary>
        public float StartSeconds;

        /// <summary>轨道种类。</summary>
        public SpellPresentationTrackId TypeId;
    }

}
