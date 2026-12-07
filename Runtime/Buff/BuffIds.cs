using System;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     由模组 ID 和模组内部编号组成的 Buff 定义标识。
    /// </summary>
    public readonly struct BuffId : IEquatable<BuffId>, IComparable<BuffId>
    {
        /// <summary>完整的 64 位标识。</summary>
        public readonly ulong Value;

        /// <summary>
        ///     使用完整值创建 Buff 标识。
        /// </summary>
        /// <param name="value">完整的 64 位标识。</param>
        public BuffId(ulong value)
        {
            Value = value;
        }

        /// <summary>
        ///     组合模组 ID 和模组内部编号。
        /// </summary>
        /// <param name="authorId">模组 ID。</param>
        /// <param name="localId">模组内部编号。</param>
        /// <returns>组合后的 Buff 标识。</returns>
        public static BuffId Combine(uint authorId, uint localId)
        {
            return new BuffId(((ulong)authorId << 32) | localId);
        }

        /// <summary>模组 ID。</summary>
        public uint AuthorId => (uint)(Value >> 32);

        /// <summary>模组内部编号。</summary>
        public uint LocalId => (uint)Value;

        /// <inheritdoc />
        public bool Equals(BuffId other)
        {
            return Value == other.Value;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is BuffId other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        /// <inheritdoc />
        public int CompareTo(BuffId other)
        {
            return Value.CompareTo(other.Value);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{AuthorId}:{LocalId}";
        }

        /// <summary>判断两个 Buff 标识是否相等。</summary>
        /// <param name="left">左侧标识。</param>
        /// <param name="right">右侧标识。</param>
        /// <returns>相等时为 true。</returns>
        public static bool operator ==(BuffId left, BuffId right)
        {
            return left.Equals(right);
        }

        /// <summary>判断两个 Buff 标识是否不相等。</summary>
        /// <param name="left">左侧标识。</param>
        /// <param name="right">右侧标识。</param>
        /// <returns>不相等时为 true。</returns>
        public static bool operator !=(BuffId left, BuffId right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    ///     由模组 ID 和模组内部编号组成的 Buff 效果标识。
    /// </summary>
    public readonly struct BuffEffectId : IEquatable<BuffEffectId>, IComparable<BuffEffectId>
    {
        /// <summary>完整的 64 位标识。</summary>
        public readonly ulong Value;

        /// <summary>
        ///     使用完整值创建效果标识。
        /// </summary>
        /// <param name="value">完整的 64 位标识。</param>
        public BuffEffectId(ulong value)
        {
            Value = value;
        }

        /// <summary>
        ///     组合模组 ID 和模组内部编号。
        /// </summary>
        /// <param name="authorId">模组 ID。</param>
        /// <param name="localId">模组内部编号。</param>
        /// <returns>组合后的效果标识。</returns>
        public static BuffEffectId Combine(uint authorId, uint localId)
        {
            return new BuffEffectId(((ulong)authorId << 32) | localId);
        }

        /// <summary>模组 ID。</summary>
        public uint AuthorId => (uint)(Value >> 32);

        /// <summary>模组内部编号。</summary>
        public uint LocalId => (uint)Value;

        /// <inheritdoc />
        public bool Equals(BuffEffectId other)
        {
            return Value == other.Value;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is BuffEffectId other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        /// <inheritdoc />
        public int CompareTo(BuffEffectId other)
        {
            return Value.CompareTo(other.Value);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{AuthorId}:{LocalId}";
        }

        /// <summary>判断两个效果标识是否相等。</summary>
        /// <param name="left">左侧标识。</param>
        /// <param name="right">右侧标识。</param>
        /// <returns>相等时为 true。</returns>
        public static bool operator ==(BuffEffectId left, BuffEffectId right)
        {
            return left.Equals(right);
        }

        /// <summary>判断两个效果标识是否不相等。</summary>
        /// <param name="left">左侧标识。</param>
        /// <param name="right">右侧标识。</param>
        /// <returns>不相等时为 true。</returns>
        public static bool operator !=(BuffEffectId left, BuffEffectId right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    ///     由模组 ID 和模组内部编号组成的外部信号标识。
    /// </summary>
    public readonly struct BuffSignalId : IEquatable<BuffSignalId>, IComparable<BuffSignalId>
    {
        /// <summary>完整的 64 位标识。</summary>
        public readonly ulong Value;

        /// <summary>
        ///     使用完整值创建信号标识。
        /// </summary>
        /// <param name="value">完整的 64 位标识。</param>
        public BuffSignalId(ulong value)
        {
            Value = value;
        }

        /// <summary>
        ///     组合模组 ID 和模组内部编号。
        /// </summary>
        /// <param name="authorId">模组 ID。</param>
        /// <param name="localId">模组内部编号。</param>
        /// <returns>组合后的信号标识。</returns>
        public static BuffSignalId Combine(uint authorId, uint localId)
        {
            return new BuffSignalId(((ulong)authorId << 32) | localId);
        }

        /// <summary>模组 ID。</summary>
        public uint AuthorId => (uint)(Value >> 32);

        /// <summary>模组内部编号。</summary>
        public uint LocalId => (uint)Value;

        /// <inheritdoc />
        public bool Equals(BuffSignalId other)
        {
            return Value == other.Value;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is BuffSignalId other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        /// <inheritdoc />
        public int CompareTo(BuffSignalId other)
        {
            return Value.CompareTo(other.Value);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{AuthorId}:{LocalId}";
        }

        /// <summary>判断两个信号标识是否相等。</summary>
        /// <param name="left">左侧标识。</param>
        /// <param name="right">右侧标识。</param>
        /// <returns>相等时为 true。</returns>
        public static bool operator ==(BuffSignalId left, BuffSignalId right)
        {
            return left.Equals(right);
        }

        /// <summary>判断两个信号标识是否不相等。</summary>
        /// <param name="left">左侧标识。</param>
        /// <param name="right">右侧标识。</param>
        /// <returns>不相等时为 true。</returns>
        public static bool operator !=(BuffSignalId left, BuffSignalId right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    ///     由模组 ID 和模组内部编号组成的事件标识。
    /// </summary>
    public readonly struct BuffEventId : IEquatable<BuffEventId>, IComparable<BuffEventId>
    {
        /// <summary>完整的 64 位标识。</summary>
        public readonly ulong Value;

        /// <summary>使用完整值创建事件标识。</summary>
        public BuffEventId(ulong value)
        {
            Value = value;
        }

        /// <summary>组合模组 ID 和模组内部编号。</summary>
        public static BuffEventId Combine(uint authorId, uint localId)
        {
            return new BuffEventId(((ulong)authorId << 32) | localId);
        }

        /// <summary>模组 ID。</summary>
        public uint AuthorId => (uint)(Value >> 32);

        /// <summary>模组内部编号。</summary>
        public uint LocalId => (uint)Value;

        /// <inheritdoc />
        public bool Equals(BuffEventId other)
        {
            return Value == other.Value;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is BuffEventId other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        /// <inheritdoc />
        public int CompareTo(BuffEventId other)
        {
            return Value.CompareTo(other.Value);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{AuthorId}:{LocalId}";
        }

        public static bool operator ==(BuffEventId left, BuffEventId right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(BuffEventId left, BuffEventId right)
        {
            return !left.Equals(right);
        }
    }

}