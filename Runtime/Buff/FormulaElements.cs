using System;
using System.Collections.Generic;
using System.Reflection;
using FixedMathSharp;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     公式计算时能看到的效果上下文。按值传递，自定义元素不要保存它。
    /// </summary>
    public readonly struct FormulaArgs
    {
        /// <summary>正在执行的效果上下文。</summary>
        public readonly BuffEffectContext Context;

        /// <summary>
        ///     记下这次效果上下文。
        /// </summary>
        /// <param name="context">正在执行的效果上下文。</param>
        public FormulaArgs(in BuffEffectContext context)
        {
            Context = context;
        }
    }

    /// <summary>
    ///     一次元素调用的参数，最多 8 个。放在栈上，不分配。
    /// </summary>
    public readonly struct FormulaInputs
    {
        readonly Fixed64 _0;
        readonly Fixed64 _1;
        readonly Fixed64 _2;
        readonly Fixed64 _3;
        readonly Fixed64 _4;
        readonly Fixed64 _5;
        readonly Fixed64 _6;
        readonly Fixed64 _7;

        /// <summary>参数个数。</summary>
        public readonly int Count;

        /// <summary>
        ///     从计算栈复制参数。
        /// </summary>
        /// <param name="values">已经求值的参数。</param>
        public FormulaInputs(ReadOnlySpan<Fixed64> values)
        {
            Count = values.Length;
            _0 = Count > 0 ? values[0] : default;
            _1 = Count > 1 ? values[1] : default;
            _2 = Count > 2 ? values[2] : default;
            _3 = Count > 3 ? values[3] : default;
            _4 = Count > 4 ? values[4] : default;
            _5 = Count > 5 ? values[5] : default;
            _6 = Count > 6 ? values[6] : default;
            _7 = Count > 7 ? values[7] : default;
        }

        /// <summary>按下标取参数。越界时是 0。</summary>
        public Fixed64 this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return _0;
                    case 1: return _1;
                    case 2: return _2;
                    case 3: return _3;
                    case 4: return _4;
                    case 5: return _5;
                    case 6: return _6;
                    case 7: return _7;
                    default: return default;
                }
            }
        }
    }

    /// <summary>
    ///     项目自定义公式元素。标在公开静态方法上。
    ///     方法形参是 <see cref="FormulaArgs" /> 和 <see cref="FormulaInputs" />，返回 <see cref="Fixed64" />。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class FormulaElementAttribute : Attribute
    {
        /// <summary>
        ///     声明一个公式元素。
        /// </summary>
        /// <param name="authorId">模组 ID。</param>
        /// <param name="localId">模组内部编号。</param>
        /// <param name="name">公式里写的名字。</param>
        public FormulaElementAttribute(uint authorId, uint localId, string name)
        {
            AuthorId = authorId;
            LocalId = localId;
            Name = name ?? string.Empty;
        }

        /// <summary>模组 ID。</summary>
        public uint AuthorId { get; }

        /// <summary>模组内部编号。</summary>
        public uint LocalId { get; }

        /// <summary>公式里写的名字。</summary>
        public string Name { get; }
    }

    /// <summary>
    ///     已登记的公式元素。启动时把静态方法收成委托，计算时按编号调用。
    /// </summary>
    public static class FormulaElements
    {
        /// <summary>自定义元素的调用约定。</summary>
        public delegate Fixed64 Function(FormulaArgs args, FormulaInputs inputs);

        static readonly List<Entry> Entries = new List<Entry>();
        static readonly Dictionary<ulong, int> ById = new Dictionary<ulong, int>();
        static readonly Dictionary<string, int> ByName = new Dictionary<string, int>(StringComparer.Ordinal);
        static readonly HashSet<string> Assemblies = new HashSet<string>(StringComparer.Ordinal);
        static bool _scanned;

        /// <summary>已登记元素的数量。</summary>
        public static int Count => Entries.Count;

        /// <summary>
        ///     扫描程序集里的静态公式元素并登记。同一个编号再出现时保留先登记的。
        /// </summary>
        /// <param name="assembly">要扫描的程序集。</param>
        /// <summary>
        ///     扫描当前进程里已经载入的程序集。每个程序集只扫一次。
        /// </summary>
        public static void CollectLoaded()
        {
            if (_scanned) return;

            _scanned = true;
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var index = 0; index < assemblies.Length; index++) Collect(assemblies[index]);
        }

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

            for (var typeIndex = 0; typeIndex < types.Length; typeIndex++)
            {
                var type = types[typeIndex];
                if (type == null) continue;

                var methods = type.GetMethods(BindingFlags.Static | BindingFlags.Public);
                for (var methodIndex = 0; methodIndex < methods.Length; methodIndex++)
                    TryAdd(methods[methodIndex]);
            }
        }

        /// <summary>
        ///     按公式里的名字查找元素。
        /// </summary>
        /// <param name="name">公式里写的名字。</param>
        /// <param name="index">调用编号。</param>
        /// <returns>找到时为 true。</returns>
        public static bool TryIndex(string name, out int index)
        {
            return ByName.TryGetValue(name ?? string.Empty, out index);
        }

        /// <summary>
        ///     取出调用编号对应的委托。
        /// </summary>
        /// <param name="index">调用编号。</param>
        /// <param name="function">静态方法委托。</param>
        /// <returns>编号有效时为 true。</returns>
        public static bool TryFunction(int index, out Function function)
        {
            if ((uint)index >= (uint)Entries.Count)
            {
                function = null;
                return false;
            }

            function = Entries[index].Function;
            return function != null;
        }

        /// <summary>
        ///     把已登记的名字追加到列表，供编辑器插入。
        /// </summary>
        /// <param name="names">追加目标。</param>
        public static void CopyNames(List<string> names)
        {
            if (names == null) return;

            for (var index = 0; index < Entries.Count; index++) names.Add(Entries[index].Name);
        }

        static void TryAdd(MethodInfo method)
        {
            var declared = method.GetCustomAttribute<FormulaElementAttribute>();
            if (declared == null) return;

            if (!IsCallable(method) || !IsName(declared.Name) || IsKeyword(declared.Name)) return;

            var id = ((ulong)declared.AuthorId << 32) | declared.LocalId;
            if (ById.ContainsKey(id) || ByName.ContainsKey(declared.Name)) return;

            Function function;
            try
            {
                function = (Function)method.CreateDelegate(typeof(Function));
            }
            catch (ArgumentException)
            {
                return;
            }

            var index = Entries.Count;
            Entries.Add(new Entry
            {
                Name = declared.Name,
                Function = function
            });
            ById.Add(id, index);
            ByName.Add(declared.Name, index);
        }

        static bool IsCallable(MethodInfo method)
        {
            if (method.ReturnType != typeof(Fixed64)) return false;

            var parameters = method.GetParameters();
            return parameters.Length == 2
                   && parameters[0].ParameterType == typeof(FormulaArgs)
                   && parameters[1].ParameterType == typeof(FormulaInputs);
        }

        internal static bool IsName(string name)
        {
            if (string.IsNullOrEmpty(name) || !IsNameStart(name[0])) return false;

            for (var index = 1; index < name.Length; index++)
            {
                if (!IsNamePart(name[index])) return false;
            }

            return true;
        }

        internal static bool IsKeyword(string name)
        {
            return name == "attr"
                   || name == "tag"
                   || name == "属性"
                   || name == "属性编号"
                   || name == "attrId"
                   || name == "标签"
                   || name == "目标"
                   || name == "来源"
                   || name == "target"
                   || name == "source"
                   || name == "层数"
                   || name == "原层数"
                   || name == "剩余"
                   || name == "原剩余"
                   || name == "stacks"
                   || name == "oldStacks"
                   || name == "remain"
                   || name == "oldRemain";
        }

        internal static bool IsNameStart(char value)
        {
            return value == '_' || char.IsLetter(value);
        }

        internal static bool IsNamePart(char value)
        {
            return value == '_' || char.IsLetterOrDigit(value);
        }

        sealed class Entry
        {
            public Function Function;
            public string Name;
        }
    }
}
