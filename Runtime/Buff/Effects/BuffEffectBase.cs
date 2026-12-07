using System;
using System.Collections.Generic;
using System.Reflection;
using Google.Protobuf;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     效果行为基类。参数留在 protobuf 消息里，子类在执行时转成自己的消息类型。
    /// </summary>
    public abstract class BuffEffectBase
    {
        private static readonly AddModifierBuffEffect AddModifier = new();
        private static readonly RequestCurrentValueBuffEffect RequestCurrentValue = new();
        private static readonly GrantTagBuffEffect GrantTag = new();
        private static readonly RemoveTagBuffEffect RemoveTag = new();
        private static readonly ApplyBuffEffect ApplyBuff = new();
        private static readonly RemoveBuffEffect RemoveBuff = new();
        private static readonly DispelByTagBuffEffect DispelByTag = new();
        private static readonly ChangeStacksBuffEffect ChangeStacks = new();
        private static readonly RefreshDurationBuffEffect RefreshDuration = new();
        private static readonly SummonUnitBuffEffect SummonUnit = new();
        private static readonly CastSpellBuffEffect CastSpell = new();
        private static readonly WriteEventFieldBuffEffect WriteEventField = new();

        /// <summary>
        ///     用本次请求和对应的参数消息执行效果。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">AddModuleData 解析出的参数消息。没有参数时为 null。</param>
        public abstract void Execute(in BuffEffectContext context, IMessage parameters);

        /// <summary>
        ///     按效果标识取得内置效果行为。同一类型共用一个无状态实例。
        /// </summary>
        /// <param name="effectId">效果标识。</param>
        /// <returns>内置效果；不是内置效果时为 null。</returns>
        internal static BuffEffectBase Create(BuffEffectId effectId)
        {
            if (effectId.AuthorId != LibraryBuff.AuthorId) return null;

            switch (effectId.LocalId)
            {
                case 1: return AddModifier;
                case 2: return RequestCurrentValue;
                case 3: return GrantTag;
                case 4: return RemoveTag;
                case 5: return ApplyBuff;
                case 6: return RemoveBuff;
                case 7: return DispelByTag;
                case 8: return ChangeStacks;
                case 9: return RefreshDuration;
                case 10: return SummonUnit;
                case 11: return CastSpell;
                case 12: return WriteEventField;
                default: return null;
            }
        }

        /// <summary>
        ///     收集程序集里带效果声明的具体子类。
        /// </summary>
        /// <param name="assembly">要扫描的程序集。</param>
        /// <param name="destination">追加找到的类型。</param>
        public static void Collect(Assembly assembly, List<Type> destination)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));

            if (destination == null) throw new ArgumentNullException(nameof(destination));

            var types = assembly.GetTypes();
            for (var index = 0; index < types.Length; index++)
            {
                var type = types[index];
                if (type.IsAbstract || !typeof(BuffEffectBase).IsAssignableFrom(type)) continue;

                if (type.GetCustomAttribute<BuffEffectAttribute>() == null) continue;

                destination.Add(type);
            }
        }
    }
}