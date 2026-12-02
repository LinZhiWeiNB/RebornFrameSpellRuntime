using System;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     效果上的一条公式。编辑器保存源码，运行时再编译。
    /// </summary>
    public readonly struct Formula : IEquatable<Formula>
    {
        /// <summary>公式源码。</summary>
        public readonly string Source;

        /// <summary>
        ///     保存公式源码。
        /// </summary>
        /// <param name="source">公式源码。null 按空公式处理。</param>
        public Formula(string source)
        {
            Source = source ?? string.Empty;
        }

        /// <inheritdoc />
        public bool Equals(Formula other)
        {
            return string.Equals(Source, other.Source, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is Formula other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Source == null ? 0 : StringComparer.Ordinal.GetHashCode(Source);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return Source ?? string.Empty;
        }
    }
}
