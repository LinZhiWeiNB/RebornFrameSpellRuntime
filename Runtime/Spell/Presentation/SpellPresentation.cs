using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>一次表现演出能看到的施法信息。延迟结束时才会调用播放。</summary>
    public struct SpellPresentationContext
    {
        /// <summary>相对施法开始的延迟，单位秒。播放被调用时这段延迟已经结束。</summary>
        public float DelaySeconds;

        /// <summary>轨道自己的时长，单位秒。0 表示一直播到法术实例结束。</summary>
        public float DurationSeconds;

        /// <summary>法术实例。</summary>
        public long InstanceId;

        /// <summary>持有者稳定 ID。</summary>
        public ulong OwnerStableId;

        /// <summary>法术定义。</summary>
        public SpellId SpellId;
    }

    /// <summary>
    ///     一种表现轨道的工厂。技能包按种类把参数交给它预备和创建。
    /// </summary>
    public interface ISpellPresentationTrackFactory
    {
        /// <summary>
        ///     预备这条轨道引用的资源。相同参数可以多次调用，结果应保持一致。
        /// </summary>
        /// <param name="parameters">轨道参数。调用返回后不得再使用这块内存。</param>
        void Prepare(ReadOnlySpan<byte> parameters);

        /// <summary>
        ///     为一次施法创建播放器。此时还没有开始播放。
        /// </summary>
        /// <param name="parameters">轨道参数。调用返回后不得再使用这块内存。</param>
        /// <param name="context">这次施法的信息。</param>
        /// <returns>尚未播放的轨道。</returns>
        ISpellPresentationTrack Create(ReadOnlySpan<byte> parameters, in SpellPresentationContext context);
    }

    /// <summary>一次施法上的一条表现轨道。</summary>
    public interface ISpellPresentationTrack
    {
        /// <summary>立刻开始播放。延迟已由技能包等待完毕。</summary>
        void Play();

        /// <summary>
        ///     停止并释放这次播放。尚未播放就停止，表示施法在延迟期间结束。
        ///     <see cref="SpellEndReason.None" /> 表示轨道自己的时长到了，法术实例还在。
        /// </summary>
        /// <param name="reason">停止原因。</param>
        void Stop(SpellEndReason reason);

        /// <summary>
        ///     把这次播放摆到片段内第 <paramref name="time" /> 秒。
        ///     <paramref name="play" /> 为 false 时摆完停住，为 true 时从这一秒继续播放。
        /// </summary>
        /// <param name="time">相对片段起点的秒数，0 是片段开头。</param>
        /// <param name="play">摆完后是否继续播放。</param>
        void Show(float time, bool play);
    }

    /// <summary>
    ///     统筹表现轨道的注册、资源预备、延迟和停止。采样由轨道包自己进行。
    /// </summary>
    public static class SpellPresentation
    {
        private static readonly Dictionary<ulong, ISpellPresentationTrackFactory> Factories = new();
        private static readonly Dictionary<ulong, Runtime> Runtimes = new();
        private static Preview _preview;
        private static float _frameDuration;

        /// <summary>一个逻辑帧的秒数。还没设置时为 0。</summary>
        public static float FrameDuration => _frameDuration;

        /// <summary>
        ///     注册一种轨道。官方轨道包在加载时注册，游戏也可以注册自己的种类。
        /// </summary>
        /// <param name="typeId">轨道种类。</param>
        /// <param name="factory">该种类的工厂。</param>
        /// <exception cref="ArgumentException">种类无效。</exception>
        /// <exception cref="ArgumentNullException">工厂为 null。</exception>
        /// <exception cref="InvalidOperationException">这个种类已经注册过。</exception>
        public static void Register(SpellPresentationTrackId typeId, ISpellPresentationTrackFactory factory)
        {
            if (typeId.Value == 0) throw new ArgumentException("表现轨道种类无效。", nameof(typeId));

            if (factory == null) throw new ArgumentNullException(nameof(factory));

            if (!Factories.TryAdd(typeId.Value, factory))
                throw new InvalidOperationException($"表现轨道 {typeId} 已经注册。");
        }

        /// <summary>这个种类是否已经注册。</summary>
        /// <param name="typeId">轨道种类。</param>
        /// <returns>已注册时为 true。</returns>
        public static bool IsRegistered(SpellPresentationTrackId typeId)
        {
            return Factories.ContainsKey(typeId.Value);
        }

        /// <summary>
        ///     设置一个逻辑帧对应的表现秒数。起始帧和持续帧只在施法开始时按这个值换算一次。
        /// </summary>
        /// <param name="seconds">一个逻辑帧的秒数，必须大于 0。</param>
        /// <exception cref="ArgumentOutOfRangeException">秒数小于等于 0。</exception>
        public static void SetFrameDuration(float seconds)
        {
            if (seconds <= 0f) throw new ArgumentOutOfRangeException(nameof(seconds), "逻辑帧时长必须大于 0。");

            _frameDuration = seconds;
        }

        /// <summary>
        ///     按目录里的表现轨道调用已注册工厂的预备。同一种类、同一份参数只预备一次。
        ///     没有注册的种类会跳过。
        /// </summary>
        /// <param name="catalog">已经冻结的法术目录。</param>
        /// <exception cref="ArgumentException">目录尚未创建。</exception>
        /// <exception cref="InvalidOperationException">存在已注册轨道，但还没有设置逻辑帧时长。</exception>
        public static void Prepare(BlobAssetReference<SpellCatalogBlob> catalog)
        {
            if (!catalog.IsCreated) throw new ArgumentException("法术目录尚未创建。", nameof(catalog));

            var seen = new HashSet<PreparedKey>();
            var matched = false;
            ref var tracks = ref catalog.Value.Tracks;
            for (var index = 0; index < tracks.Length; index++)
            {
                var track = tracks[index];
                if (!Factories.TryGetValue(track.TypeId.Value, out var factory)) continue;

                matched = true;
                var parameters = CopyParameters(catalog, track.ParameterStart, track.ParameterCount);
                if (!seen.Add(new PreparedKey(track.TypeId.Value, parameters))) continue;

                factory.Prepare(parameters);
            }

            if (matched && _frameDuration <= 0f)
                throw new InvalidOperationException("预备表现轨道前要先设置逻辑帧时长。");
        }

        /// <summary>
        ///     用表现时钟推进延迟和轨道自己的时长。游戏在每个渲染帧调用一次。
        /// </summary>
        /// <param name="deltaSeconds">距上一渲染帧的秒数。</param>
        /// <exception cref="ArgumentOutOfRangeException">秒数小于 0。</exception>
        public static void Advance(float deltaSeconds)
        {
            if (deltaSeconds < 0f) throw new ArgumentOutOfRangeException(nameof(deltaSeconds), "表现推进秒数不能小于 0。");

            foreach (var runtime in Runtimes.Values) runtime.Advance(deltaSeconds);
            AdvancePreview(deltaSeconds);
        }

        /// <summary>
        ///     按目录里的技能配置，把全部表现摆到施法开始后的 <paramref name="time" /> 秒。
        ///     只调度这一秒落在片段内的轨道。片段外的轨道会停掉。
        ///     <paramref name="play" /> 为 false 时各插件摆完暂停，为 true 时从这一秒继续播放。
        /// </summary>
        /// <param name="catalog">已经冻结的法术目录。</param>
        /// <param name="spellId">要预览的法术。</param>
        /// <param name="ownerStableId">持有者稳定 ID。插件用它找到单位身上的骨架或挂点。</param>
        /// <param name="time">相对施法开始的秒数。</param>
        /// <param name="play">摆完后是否继续播放。</param>
        public static void ShowTime(
            BlobAssetReference<SpellCatalogBlob> catalog,
            SpellId spellId,
            ulong ownerStableId,
            float time,
            bool play)
        {
            ShowPreview(catalog, spellId, ownerStableId, time, play, 0, false);
        }

        /// <summary>
        ///     只重建并摆正某一种表现轨道，其它种类保持不动。
        /// </summary>
        /// <param name="catalog">已经冻结的法术目录。</param>
        /// <param name="spellId">要预览的法术。</param>
        /// <param name="ownerStableId">持有者稳定 ID。</param>
        /// <param name="typeId">要刷新的轨道种类。</param>
        /// <param name="time">相对施法开始的秒数。</param>
        /// <param name="play">摆完后是否继续播放。</param>
        public static void RefreshType(
            BlobAssetReference<SpellCatalogBlob> catalog,
            SpellId spellId,
            ulong ownerStableId,
            SpellPresentationTrackId typeId,
            float time,
            bool play)
        {
            ShowPreview(catalog, spellId, ownerStableId, time, play, typeId.Value, true);
        }

        private static void ShowPreview(
            BlobAssetReference<SpellCatalogBlob> catalog,
            SpellId spellId,
            ulong ownerStableId,
            float time,
            bool play,
            ulong typeId,
            bool recreate)
        {
            if (!catalog.IsCreated) throw new ArgumentException("法术目录尚未创建。", nameof(catalog));
            if (float.IsNaN(time) || time < 0f) throw new ArgumentOutOfRangeException(nameof(time), "秒数不能小于 0。");
            if (_frameDuration <= 0f)
                throw new InvalidOperationException("摆表现前要先设置逻辑帧时长。");
            if (!SpellCatalog.TryFindDefinitionIndex(catalog, spellId, out var definitionIndex))
                throw new ArgumentException($"法术 {spellId} 不在目录里。", nameof(spellId));

            if (_preview == null) _preview = new Preview();
            if (_preview.Time < 0f || _preview.SpellId != spellId || _preview.OwnerStableId != ownerStableId)
            {
                StopPreviewTracks(SpellEndReason.None);
                _preview.Tracks.Clear();
                _preview.SpellId = spellId;
                _preview.OwnerStableId = ownerStableId;
            }

            _preview.Catalog = catalog;
            _preview.DefinitionIndex = definitionIndex;
            _preview.Time = time;
            _preview.Playing = play;
            ReconcilePreview(time, play, true, typeId, recreate);
        }

        /// <summary>
        ///     清空轨道注册、逻辑帧时长和仍在播放的轨道。
        /// </summary>
        public static void Reset()
        {
            StopPreviewTracks(SpellEndReason.None);
            _preview = null;
            foreach (var runtime in Runtimes.Values) runtime.StopAll(SpellEndReason.None);

            Runtimes.Clear();
            Factories.Clear();
            _frameDuration = 0f;
        }

        internal static void Attach(World world)
        {
            Runtimes[world.SequenceNumber] = new Runtime();
        }

        internal static void Detach(World world)
        {
            if (!world.IsCreated) return;

            if (!Runtimes.Remove(world.SequenceNumber, out var runtime)) return;

            runtime.StopAll(SpellEndReason.None);
        }

        internal static void Dispatch(World world)
        {
            if (!Runtimes.TryGetValue(world.SequenceNumber, out var runtime)) return;

            runtime.Dispatch(world.EntityManager);
        }

        private static void AdvancePreview(float deltaSeconds)
        {
            if (_preview == null || !_preview.Playing || _frameDuration <= 0f || !_preview.Catalog.IsCreated) return;

            _preview.Time += deltaSeconds;
            if (_preview.Time < 0f) _preview.Time = 0f;
            ReconcilePreview(_preview.Time, true, false, 0, false);
        }

        /// <summary>停掉预览轨道。不撤销工厂注册，也不清逻辑帧时长。</summary>
        public static void StopPreview()
        {
            StopPreviewTracks(SpellEndReason.None);
            if (_preview == null) return;

            _preview.Playing = false;
            _preview.Time = -1f;
        }

        private static void ReconcilePreview(float time, bool play, bool reshow, ulong typeId, bool recreate)
        {
            ref var definition = ref _preview.Catalog.Value.Definitions[_preview.DefinitionIndex];
            var slots = new Dictionary<ulong, int>();
            var alive = new HashSet<PreviewKey>();
            var covered = new HashSet<ulong>();
            var holdTrack = new Dictionary<ulong, int>();
            var holdSlot = new Dictionary<ulong, int>();
            var holdEnd = new Dictionary<ulong, float>();
            for (var index = 0; index < definition.TrackCount; index++)
            {
                var source = _preview.Catalog.Value.Tracks[definition.TrackStart + index];
                var type = source.TypeId.Value;
                var slot = 0;
                if (slots.TryGetValue(type, out var used)) slot = used;
                slots[type] = slot + 1;
                if (typeId != 0 && type != typeId) continue;

                var end = source.StartSeconds + source.DurationSeconds;
                if (source.DurationSeconds > 0f && time >= end
                    && (!holdEnd.TryGetValue(type, out var best) || end >= best))
                {
                    holdEnd[type] = end;
                    holdTrack[type] = index;
                    holdSlot[type] = slot;
                }

                if (!Covers(time, source.StartSeconds, source.DurationSeconds, definition.DurationFrames)) continue;

                covered.Add(type);
                TouchPreviewTrack(index, slot, time, play, reshow, recreate, alive);
            }

            foreach (var pair in holdTrack)
            {
                if (covered.Contains(pair.Key)) continue;

                TouchPreviewTrack(pair.Value, holdSlot[pair.Key], time, play, reshow, recreate, alive);
            }

            var remove = new List<PreviewKey>();
            foreach (var pair in _preview.Tracks)
            {
                if (typeId != 0 && pair.Key.Type != typeId) continue;
                if (alive.Contains(pair.Key)) continue;

                pair.Value.Stop(SpellEndReason.None);
                remove.Add(pair.Key);
            }

            for (var index = 0; index < remove.Count; index++) _preview.Tracks.Remove(remove[index]);
        }

        private static void TouchPreviewTrack(
            int trackIndex,
            int slot,
            float time,
            bool play,
            bool reshow,
            bool recreate,
            HashSet<PreviewKey> alive)
        {
            ref var definition = ref _preview.Catalog.Value.Definitions[_preview.DefinitionIndex];
            var source = _preview.Catalog.Value.Tracks[definition.TrackStart + trackIndex];
            var type = source.TypeId.Value;
            if (!Factories.TryGetValue(type, out var factory)) return;

            var key = new PreviewKey(type, slot);
            alive.Add(key);
            var exists = _preview.Tracks.TryGetValue(key, out var player);
            if (exists && recreate)
            {
                player.Stop(SpellEndReason.None);
                _preview.Tracks.Remove(key);
                exists = false;
            }

            if (!exists)
            {
                var parameters = CopyParameters(_preview.Catalog, source.ParameterStart, source.ParameterCount);
                var context = new SpellPresentationContext
                {
                    DelaySeconds = source.StartSeconds,
                    DurationSeconds = source.DurationSeconds,
                    OwnerStableId = _preview.OwnerStableId,
                    SpellId = _preview.SpellId
                };
                player = factory.Create(parameters, context);
                _preview.Tracks.Add(key, player);
            }

            if (!exists || reshow)
                player.Show(Math.Max(0f, time - source.StartSeconds), play);
        }

        private static bool Covers(float time, float startSeconds, float durationSeconds, int spellDurationFrames)
        {
            if (time < startSeconds) return false;
            if (durationSeconds > 0f) return time < startSeconds + durationSeconds;
            if (spellDurationFrames > 0 && _frameDuration > 0f)
                return time < spellDurationFrames * _frameDuration;
            return true;
        }

        private static void StopPreviewTracks(SpellEndReason reason)
        {
            if (_preview == null) return;

            foreach (var track in _preview.Tracks.Values) track.Stop(reason);
            _preview.Tracks.Clear();
            _preview.Playing = false;
        }

        private static byte[] CopyParameters(BlobAssetReference<SpellCatalogBlob> catalog, int start, int count)
        {
            if (count == 0) return Array.Empty<byte>();

            var bytes = new byte[count];
            ref var parameters = ref catalog.Value.Parameters;
            for (var index = 0; index < count; index++) bytes[index] = parameters[start + index];

            return bytes;
        }

        private readonly struct PreparedKey : IEquatable<PreparedKey>
        {
            private readonly ulong _typeId;
            private readonly byte[] _parameters;

            public PreparedKey(ulong typeId, byte[] parameters)
            {
                _typeId = typeId;
                _parameters = parameters;
            }

            public bool Equals(PreparedKey other)
            {
                if (_typeId != other._typeId || _parameters.Length != other._parameters.Length) return false;

                for (var index = 0; index < _parameters.Length; index++)
                    if (_parameters[index] != other._parameters[index])
                        return false;

                return true;
            }

            public override bool Equals(object obj)
            {
                return obj is PreparedKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                var hash = _typeId.GetHashCode();
                for (var index = 0; index < _parameters.Length; index++) hash = (hash * 397) ^ _parameters[index];

                return hash;
            }
        }

        private sealed class Runtime
        {
            private readonly List<ScheduledTrack> _tracks = new();

            public void Dispatch(EntityManager entityManager)
            {
                using var query = entityManager.CreateEntityQuery(ComponentType.ReadOnly<SpellCatalogReference>());
                if (query.CalculateEntityCount() != 1) return;

                var catalog = query.GetSingleton<SpellCatalogReference>().Value;
                using var owners = entityManager.CreateEntityQuery(ComponentType.ReadOnly<SpellResolvedEvent>());
                using var entities = owners.ToEntityArray(Allocator.Temp);
                for (var entityIndex = 0; entityIndex < entities.Length; entityIndex++)
                {
                    var events = entityManager.GetBuffer<SpellResolvedEvent>(entities[entityIndex]);
                    for (var eventIndex = 0; eventIndex < events.Length; eventIndex++)
                    {
                        var resolved = events[eventIndex];
                        if (resolved.Kind == SpellResolvedEventKind.Started) OnStarted(catalog, resolved);
                        else if (resolved.Kind == SpellResolvedEventKind.Ended) OnEnded(resolved);
                    }
                }
            }

            public void Advance(float deltaSeconds)
            {
                for (var index = 0; index < _tracks.Count; index++)
                {
                    var track = _tracks[index];
                    var elapsed = deltaSeconds;
                    if (!track.Playing)
                    {
                        track.DelayRemaining -= deltaSeconds;
                        if (track.DelayRemaining > 0f) continue;

                        elapsed = -track.DelayRemaining;
                        track.Track.Play();
                        track.Playing = true;
                    }

                    if (track.FollowInstance) continue;

                    track.DurationRemaining -= elapsed;
                    if (track.DurationRemaining > 0f) continue;

                    track.Track.Stop(SpellEndReason.None);
                    track.Finished = true;
                }

                RemoveFinished();
            }

            public void StopAll(SpellEndReason reason)
            {
                for (var index = 0; index < _tracks.Count; index++) _tracks[index].Track.Stop(reason);

                _tracks.Clear();
            }

            private void OnStarted(BlobAssetReference<SpellCatalogBlob> catalog, SpellResolvedEvent resolved)
            {
                if (!SpellCatalog.TryFindDefinitionIndex(catalog, resolved.SpellId, out var definitionIndex)) return;

                ref var definition = ref catalog.Value.Definitions[definitionIndex];
                for (var index = 0; index < definition.TrackCount; index++)
                {
                    var track = catalog.Value.Tracks[definition.TrackStart + index];
                    if (!Factories.TryGetValue(track.TypeId.Value, out var factory)) continue;

                    if (_frameDuration <= 0f)
                        throw new InvalidOperationException("播放表现轨道前要先设置逻辑帧时长。");

                    var parameters = CopyParameters(catalog, track.ParameterStart, track.ParameterCount);
                    var context = new SpellPresentationContext
                    {
                        DelaySeconds = track.StartSeconds,
                        DurationSeconds = track.DurationSeconds,
                        InstanceId = resolved.InstanceId,
                        OwnerStableId = resolved.OwnerStableId,
                        SpellId = resolved.SpellId
                    };
                    var scheduled = new ScheduledTrack
                    {
                        InstanceId = resolved.InstanceId,
                        Track = factory.Create(parameters, context),
                        DelayRemaining = context.DelaySeconds,
                        DurationRemaining = track.DurationSeconds,
                        FollowInstance = track.DurationSeconds == 0f
                    };
                    if (scheduled.DelayRemaining <= 0f)
                    {
                        scheduled.Track.Play();
                        scheduled.Playing = true;
                    }

                    _tracks.Add(scheduled);
                }
            }

            private void OnEnded(SpellResolvedEvent resolved)
            {
                for (var index = 0; index < _tracks.Count; index++)
                {
                    var track = _tracks[index];
                    if (track.InstanceId != resolved.InstanceId || track.Finished) continue;

                    track.Track.Stop(resolved.EndReason);
                    track.Finished = true;
                }

                RemoveFinished();
            }

            private void RemoveFinished()
            {
                var write = 0;
                for (var index = 0; index < _tracks.Count; index++)
                {
                    if (_tracks[index].Finished) continue;

                    _tracks[write] = _tracks[index];
                    write++;
                }

                if (write < _tracks.Count) _tracks.RemoveRange(write, _tracks.Count - write);
            }
        }

        private readonly struct PreviewKey : IEquatable<PreviewKey>
        {
            public readonly ulong Type;
            public readonly int Slot;

            public PreviewKey(ulong type, int slot)
            {
                Type = type;
                Slot = slot;
            }

            public bool Equals(PreviewKey other)
            {
                return Type == other.Type && Slot == other.Slot;
            }

            public override bool Equals(object obj)
            {
                return obj is PreviewKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((int)Type * 397) ^ Slot;
                }
            }
        }

        private sealed class Preview
        {
            public BlobAssetReference<SpellCatalogBlob> Catalog;
            public int DefinitionIndex;
            public ulong OwnerStableId;
            public bool Playing;
            public SpellId SpellId;
            public float Time = -1f;
            public readonly Dictionary<PreviewKey, ISpellPresentationTrack> Tracks = new();
        }

        private sealed class ScheduledTrack
        {
            public float DelayRemaining;
            public float DurationRemaining;
            public bool Finished;
            public bool FollowInstance;
            public long InstanceId;
            public bool Playing;
            public ISpellPresentationTrack Track;
        }
    }
}
