using System;
using System.Collections.Generic;
using System.Reflection;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     一条事件。项目把具体类放进引用了技能运行时的程序集，Unity 编译之后就能被编辑器看见。
    ///     当场执行的事件在发起处改完数值再返回。其余事件进入本帧队列，由 Buff 收集点执行。
    /// </summary>
    public abstract class BuffEventBase
    {
        static readonly BuffEventField[] NoFields = Array.Empty<BuffEventField>();

        readonly string _name;
        readonly bool _inline;
        readonly bool _world;
        readonly BuffEventField[] _fields;

        /// <summary>读类上的特性和字段常量。每个实例只读一次。</summary>
        protected BuffEventBase()
        {
            var type = GetType();
            var named = type.GetCustomAttribute<BuffEventAttribute>();
            _name = named == null || string.IsNullOrEmpty(named.Name) ? type.Name : named.Name;
            _inline = named != null && named.Inline;
            _world = named != null && named.World;
            _fields = ReadFields(type);
        }

        /// <summary>事件标识。</summary>
        public abstract BuffEventId Id { get; }

        /// <summary>编辑器里显示的名字。来自 <see cref="BuffEventAttribute" />。</summary>
        public string Name => _name;

        /// <summary>为 true 时就地执行订阅，效果可以改可写字段。为 false 时进入队列。</summary>
        public bool Inline => _inline;

        /// <summary>为 true 时任何单位身上的订阅都能听到。为 false 时只通知主体单位。</summary>
        public bool World => _world;

        /// <summary>公式字段。下标就是字段常量的值，最多 <see cref="BuffEventScope.Capacity" /> 个。</summary>
        public BuffEventField[] Fields => _fields;

        static BuffEventField[] ReadFields(Type type)
        {
            var members = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
            var slots = new BuffEventField[BuffEventScope.Capacity];
            var used = new bool[BuffEventScope.Capacity];
            var count = 0;
            for (var index = 0; index < members.Length; index++)
            {
                var member = members[index];
                var declared = member.GetCustomAttribute<BuffEventFieldAttribute>();
                if (declared == null || member.FieldType != typeof(int)) continue;

                var slot = (int)member.GetValue(null);
                if ((uint)slot >= (uint)BuffEventScope.Capacity || used[slot]) continue;

                used[slot] = true;
                slots[slot] = new BuffEventField(declared.Name, declared.Writable);
                if (slot + 1 > count) count = slot + 1;
            }

            if (count == 0) return NoFields;

            var fields = new BuffEventField[count];
            for (var index = 0; index < count; index++)
                fields[index] = used[index] ? slots[index] : new BuffEventField(string.Empty, false);

            return fields;
        }
    }

    /// <summary>事件的显示名、执行时机和听众范围。</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class BuffEventAttribute : Attribute
    {
        /// <summary>声明事件。</summary>
        /// <param name="name">编辑器里显示的名字。</param>
        /// <param name="inline">为 true 时就地执行订阅，效果可以改可写字段。为 false 时进入队列。</param>
        /// <param name="world">为 true 时任何单位身上的订阅都能听到。为 false 时只通知主体单位。</param>
        public BuffEventAttribute(string name, bool inline = false, bool world = false)
        {
            Name = name ?? string.Empty;
            Inline = inline;
            World = world;
        }

        /// <summary>编辑器里显示的名字。</summary>
        public string Name { get; }

        /// <summary>为 true 时就地执行订阅。</summary>
        public bool Inline { get; }

        /// <summary>为 true 时任何单位都能听到。</summary>
        public bool World { get; }
    }

    /// <summary>
    ///     声明一个公式字段。标在整型常量上，常量的值就是字段下标。
    ///     创建事件实例时读取，触发时不再反射。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, Inherited = false)]
    public sealed class BuffEventFieldAttribute : Attribute
    {
        /// <summary>声明字段。</summary>
        /// <param name="name">公式里写在「事件.」后面的名字。</param>
        /// <param name="writable">当场执行时效果能否写回这个字段。</param>
        public BuffEventFieldAttribute(string name, bool writable = false)
        {
            Name = name ?? string.Empty;
            Writable = writable;
        }

        /// <summary>公式里写在「事件.」后面的名字。</summary>
        public string Name { get; }

        /// <summary>当场执行时效果能否写回这个字段。</summary>
        public bool Writable { get; }
    }

    /// <summary>已经登记的事件。</summary>
    public static class BuffEvents
    {
        static readonly List<BuffEventBase> Items = new List<BuffEventBase>();
        static readonly Dictionary<ulong, int> ById = new Dictionary<ulong, int>();
        static readonly HashSet<string> Assemblies = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>已登记事件的数量。</summary>
        public static int Count => Items.Count;

        /// <summary>扫描当前进程里已经载入的程序集。每个程序集只扫一次。</summary>
        public static void CollectLoaded()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var index = 0; index < assemblies.Length; index++) Collect(assemblies[index]);
        }

        /// <summary>扫描一个程序集里的具体事件类。</summary>
        public static void Collect(Assembly assembly)
        {
            if (assembly == null) return;

            var name = assembly.FullName ?? assembly.GetName().Name;
            if (string.IsNullOrEmpty(name) || !Assemblies.Add(name)) return;

            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException failure)
            {
                types = failure.Types;
            }
            catch (Exception)
            {
                return;
            }

            if (types == null) return;

            for (var index = 0; index < types.Length; index++)
            {
                var type = types[index];
                if (type == null || type.IsAbstract || !typeof(BuffEventBase).IsAssignableFrom(type)) continue;

                var created = Activator.CreateInstance(type) as BuffEventBase;
                if (created == null || created.Id.Value == 0) continue;

                if (ById.ContainsKey(created.Id.Value)) continue;

                ById.Add(created.Id.Value, Items.Count);
                Items.Add(created);
            }
        }

        /// <summary>按标识取事件。还没扫描到时为 null。</summary>
        public static BuffEventBase Find(BuffEventId id)
        {
            CollectLoaded();
            return ById.TryGetValue(id.Value, out var index) ? Items[index] : null;
        }

        /// <summary>把显示名和标识抄给编辑器。</summary>
        public static void Copy(List<BuffEventBase> into)
        {
            CollectLoaded();
            into.Clear();
            for (var index = 0; index < Items.Count; index++) into.Add(Items[index]);

            into.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        }
    }
}
