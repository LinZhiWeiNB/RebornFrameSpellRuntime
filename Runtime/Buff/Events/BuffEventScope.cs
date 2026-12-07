using System;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     当前正在执行的事件。公式用「事件.字段」读这里的原始位，写入事件效果改可写字段。
    ///     模拟只在主线程推进，一次只放一场事件。
    /// </summary>
    public static class BuffEventScope
    {
        /// <summary>一条事件最多的字段数。</summary>
        public const int Capacity = 8;

        static readonly long[] Values = new long[Capacity];
        static readonly bool[] Writable = new bool[Capacity];
        static string[] _names = Array.Empty<string>();
        static int _count;

        /// <summary>当前事件的字段名。公式编译在这场事件里进行时使用。</summary>
        public static string[] FieldNames => _names;

        /// <summary>开始一场事件。数值按定点数原始位写入。</summary>
        public static void Begin(BuffEventField[] fields, long[] values)
        {
            _count = fields == null ? 0 : fields.Length;
            if (_count > Capacity) _count = Capacity;

            if (_names.Length != _count) _names = new string[_count];

            for (var index = 0; index < Capacity; index++)
            {
                Values[index] = 0;
                Writable[index] = false;
            }

            for (var index = 0; index < _count; index++)
            {
                _names[index] = fields[index].Name ?? string.Empty;
                Writable[index] = fields[index].Writable;
                if (values != null && index < values.Length) Values[index] = values[index];
            }
        }

        /// <summary>把可写字段抄回调用方的数组。</summary>
        public static void CopyTo(long[] values)
        {
            if (values == null) return;

            var count = values.Length < _count ? values.Length : _count;
            for (var index = 0; index < count; index++) values[index] = Values[index];
        }

        /// <summary>结束这场事件。</summary>
        public static void End()
        {
            _count = 0;
            if (_names.Length != 0) _names = Array.Empty<string>();
        }

        /// <summary>读取一个字段的定点数原始位。下标越界时为 0。</summary>
        public static long Get(int index)
        {
            if ((uint)index >= (uint)_count) return 0;

            return Values[index];
        }

        /// <summary>按名字找字段下标。没有时为 -1。</summary>
        public static int IndexOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;

            for (var index = 0; index < _count; index++)
                if (string.Equals(_names[index], name, StringComparison.Ordinal))
                    return index;

            return -1;
        }

        /// <summary>写入一个可写字段。</summary>
        public static bool TrySet(int index, long raw)
        {
            if ((uint)index >= (uint)_count || !Writable[index]) return false;

            Values[index] = raw;
            return true;
        }
    }
}
