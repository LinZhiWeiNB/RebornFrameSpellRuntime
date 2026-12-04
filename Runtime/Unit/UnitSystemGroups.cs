using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     阵亡判断窗口。每个逻辑 tick 开始时先更新本组，再回收已经声明的单位。
    ///     运行时不计算死因，也不卸载单位身上的资源。外部系统在这里读取当前状态，
    ///     并调用 <see cref="UnitAccess.TryDeclareDead" />。
    /// </summary>
    [DisableAutoCreation]
    public partial class UnitDeathJudgmentSystemGroup : ComponentSystemGroup
    {
    }
}
