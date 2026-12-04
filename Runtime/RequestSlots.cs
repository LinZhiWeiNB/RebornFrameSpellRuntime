using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>在动态缓冲末尾留一个未初始化槽位，调用方直接写入字段。</summary>
    internal static class RequestSlots
    {
        /// <summary>
        ///     把长度加一，并返回新槽位。新槽位里的原有字节不会被清掉。
        /// </summary>
        /// <typeparam name="T">缓冲元素。</typeparam>
        /// <param name="buffer">要追加的缓冲。</param>
        /// <returns>新槽位。</returns>
        public static ref T Reserve<T>(ref DynamicBuffer<T> buffer)
            where T : unmanaged
        {
            var index = buffer.Length;
            buffer.ResizeUninitialized(index + 1);
            return ref buffer.ElementAt(index);
        }
    }
}
