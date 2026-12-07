using System;
using System.Collections.Generic;
using FixedMathSharp;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     编译好的公式。计算走定点数栈，不再解析源码。
    /// </summary>
    public sealed class FormulaProgram
    {
        const int MaxInstructions = 256;
        const int MaxConstants = 64;
        const int MaxStack = 32;
        const int MaxArgs = 8;
        const byte OpConst = 1;
        const byte OpAdd = 2;
        const byte OpSub = 3;
        const byte OpMul = 4;
        const byte OpDiv = 5;
        const byte OpNeg = 6;
        const byte OpAttr = 7;
        const byte OpTag = 8;
        const byte OpCall = 9;
        const byte OpBuff = 10;
        const byte OpGt = 11;
        const byte OpGe = 12;
        const byte OpEq = 13;
        const byte OpNe = 14;
        const byte OpLe = 15;
        const byte OpLt = 16;
        const byte OpAnd = 17;
        const byte OpOr = 18;
        const byte OpNot = 19;
        const byte OpSame = 20;
        const byte OpEvent = 21;
        const byte OpStable = 22;
        const int UnitStack = 2;

        static readonly Dictionary<string, FormulaProgram> Cache =
            new Dictionary<string, FormulaProgram>(StringComparer.Ordinal);

        readonly Instruction[] _code;
        readonly Fixed64[] _constants;
        readonly int _maxStack;
        readonly byte _units;
        readonly bool _tags;

        FormulaProgram(Instruction[] code, Fixed64[] constants, int maxStack, byte units, bool tags)
        {
            _code = code;
            _constants = constants;
            _maxStack = maxStack;
            _units = units;
            _tags = tags;
        }

        /// <summary>
        ///     编译公式。空公式得到 0。同一段源码只在第一次用到时编译一次。
        /// </summary>
        /// <param name="source">公式源码。</param>
        /// <param name="program">编译结果。</param>
        /// <param name="error">失败原因。</param>
        /// <returns>可以计算时为 true。</returns>
        public static bool TryCompile(string source, out FormulaProgram program, out string error)
        {
            return TryCompile(source, BuffEventScope.FieldNames, out program, out error);
        }

        /// <summary>按给出的事件字段编译公式。</summary>
        public static bool TryCompile(
            string source,
            string[] eventFields,
            out FormulaProgram program,
            out string error)
        {
            program = null;
            var text = source ?? string.Empty;
            var fields = eventFields ?? System.Array.Empty<string>();
            var key = text + "\n" + string.Join("\u001f", fields);
            if (Cache.TryGetValue(key, out program))
            {
                error = null;
                return true;
            }

            FormulaElements.CollectLoaded();
            if (!Compiler.TryCompile(text, fields, out program, out error)) return false;

            Cache[key] = program;
            return true;
        }

        /// <summary>丢掉已编译公式。</summary>
        internal static void ClearCache()
        {
            Cache.Clear();
        }

        /// <summary>
        ///     用效果目标上的属性和标签计算结果。除以 0 时失败。
        /// </summary>
        /// <param name="context">正在执行的效果上下文。</param>
        /// <param name="value">定点结果。</param>
        /// <returns>算完时为 true。</returns>
        public bool Evaluate(in BuffEffectContext context, out Fixed64 value)
        {
            context.PrepareFormula(_units, _tags, out var units);
            return Evaluate(in context, in units, out value);
        }

        bool Evaluate(in BuffEffectContext context, in BuffEffectContext.FormulaUnits units, out Fixed64 value)
        {
            value = default;
            var count = _code.Length;
            Span<int> slots = stackalloc int[count];
            Span<byte> kinds = stackalloc byte[count];
            if (!PrepareAttributeSlots(in context, in units, slots, kinds)) return true;

            var depth = _maxStack <= 0 ? 1 : _maxStack;
            Span<Fixed64> stack = stackalloc Fixed64[depth];
            var top = 0;
            var args = new FormulaArgs(in context);
            for (var index = 0; index < _code.Length; index++)
            {
                var instruction = _code[index];
                switch (instruction.Op)
                {
                    case OpConst:
                        stack[top++] = _constants[instruction.Arg];
                        break;
                    case OpNeg:
                        stack[top - 1] = Fixed64.Zero - stack[top - 1];
                        break;
                    case OpAdd:
                        top--;
                        stack[top - 1] += stack[top];
                        break;
                    case OpSub:
                        top--;
                        stack[top - 1] -= stack[top];
                        break;
                    case OpMul:
                        top--;
                        stack[top - 1] *= stack[top];
                        break;
                    case OpDiv:
                        top--;
                        if (stack[top].m_rawValue == 0) return false;

                        stack[top - 1] /= stack[top];
                        break;
                    case OpAttr:
                        if ((instruction.Arg >> 8) == UnitStack)
                        {
                            if (top <= 0) return false;

                            var id = stack[--top];
                            if (!TryReadAttributeId(
                                    in context,
                                    id.m_rawValue,
                                    instruction.Id,
                                    instruction.Arg & 0xFF,
                                    out var read))
                            {
                                value = default;
                                return true;
                            }

                            stack[top++] = read;
                            break;
                        }

                        stack[top++] = ReadAttribute(
                            in context,
                            in units,
                            in instruction,
                            slots[index],
                            kinds[index]);
                        break;
                    case OpTag:
                        if ((instruction.Arg >> 8) == UnitStack)
                        {
                            if (top <= 0) return false;

                            var id = stack[--top];
                            stack[top++] = ReadTagId(
                                in context,
                                in units,
                                id.m_rawValue,
                                instruction.Arg,
                                instruction.Id);
                            break;
                        }

                        stack[top++] = ReadTag(in context, in units, instruction.Arg, instruction.Id);
                        break;
                    case OpStable:
                        var party = instruction.Arg == 0
                            ? context.Request.TargetStableId
                            : context.Request.SourceStableId;
                        stack[top++] = Fixed64.FromRaw(unchecked((long)party));
                        break;
                    case OpBuff:
                        stack[top++] = (Fixed64)BuffNumber(context.Request, instruction.Arg);
                        break;
                    case OpSame:
                        stack[top++] = UnitsMatch(in units, instruction.Arg) ? Fixed64.One : Fixed64.Zero;
                        break;
                    case OpEvent:
                        stack[top++] = Fixed64.FromRaw(BuffEventScope.Get(instruction.Arg));
                        break;
                    case OpGt:
                    case OpGe:
                    case OpEq:
                    case OpNe:
                    case OpLe:
                    case OpLt:
                        top--;
                        stack[top - 1] = Compare(instruction.Op, stack[top - 1], stack[top]);
                        break;
                    case OpAnd:
                        top--;
                        stack[top - 1] = Truth(stack[top - 1]) && Truth(stack[top]) ? Fixed64.One : Fixed64.Zero;
                        break;
                    case OpOr:
                        top--;
                        stack[top - 1] = Truth(stack[top - 1]) || Truth(stack[top]) ? Fixed64.One : Fixed64.Zero;
                        break;
                    case OpNot:
                        stack[top - 1] = Truth(stack[top - 1]) ? Fixed64.Zero : Fixed64.One;
                        break;
                    case OpCall:
                        if (!FormulaElements.TryFunction((int)instruction.Id, out var function)) return false;

                        var argc = instruction.Arg;
                        top -= argc;
                        var result = function(args, new FormulaInputs(stack.Slice(top, argc)));
                        stack[top++] = result;
                        break;
                    default:
                        return false;
                }
            }

            if (top != 1) return false;

            value = stack[0];
            return true;
        }

        /// <summary>
        ///     把公式当条件。结果大于 0 为真。编译结果能算，但这次除以 0 或指令失败时为假。
        /// </summary>
        /// <param name="context">来源和目标已经写在效果请求上的上下文。</param>
        /// <returns>条件成立时为 true。</returns>
        public bool TryPass(in BuffEffectContext context)
        {
            return Evaluate(in context, out var value) && value.m_rawValue > 0;
        }

        /// <summary>
        ///     按下标执行条件公式。-1 表示没有公式，直接通过。下标无效或结果不大于 0 时不通过。
        /// </summary>
        public static bool Passes(
            FormulaProgram[] programs,
            int index,
            EntityManager entityManager,
            ulong target,
            ulong source)
        {
            if (index < 0) return true;

            if (programs == null || (uint)index >= (uint)programs.Length) return false;

            var request = new BuffEffectRequest
            {
                TargetStableId = target,
                SourceStableId = source
            };
            return programs[index].TryPass(new BuffEffectContext(entityManager, request));
        }

        /// <summary>
        ///     按下标计算公式。下标无效或这次算不出来时返回 false。
        /// </summary>
        public static bool TryValue(
            FormulaProgram[] programs,
            int index,
            EntityManager entityManager,
            ulong target,
            ulong source,
            out Fixed64 value)
        {
            value = default;
            if (programs == null || index < 0 || (uint)index >= (uint)programs.Length) return false;

            var request = new BuffEffectRequest
            {
                TargetStableId = target,
                SourceStableId = source
            };
            return programs[index].Evaluate(new BuffEffectContext(entityManager, request), out value);
        }

        static bool Truth(Fixed64 value)
        {
            return value.m_rawValue > 0;
        }

        /// <summary>
        ///     比较两个单位是不是同一个实体。参数低字节、高字节各是一边，0 目标，1 来源。缺一边就是不相等。
        /// </summary>
        static bool UnitsMatch(in BuffEffectContext.FormulaUnits units, ushort sides)
        {
            var left = sides & 0xFF;
            var right = sides >> 8;
            if (!TrySlot(in units, left, out var leftEntity)) return false;

            if (left == right) return true;

            if (!TrySlot(in units, right, out var rightEntity)) return false;

            return leftEntity == rightEntity;
        }

        static bool TrySlot(in BuffEffectContext.FormulaUnits units, int slot, out Entity entity)
        {
            switch (slot)
            {
                case 0:
                    entity = units.Target;
                    return units.HasTarget;
                case 1:
                    entity = units.Source;
                    return units.HasSource;
                default:
                    entity = Entity.Null;
                    return false;
            }
        }

        static Fixed64 Compare(byte op, Fixed64 left, Fixed64 right)
        {
            var difference = left.m_rawValue.CompareTo(right.m_rawValue);
            var passed = false;
            switch (op)
            {
                case OpGt:
                    passed = difference > 0;
                    break;
                case OpGe:
                    passed = difference >= 0;
                    break;
                case OpEq:
                    passed = difference == 0;
                    break;
                case OpNe:
                    passed = difference != 0;
                    break;
                case OpLe:
                    passed = difference <= 0;
                    break;
                case OpLt:
                    passed = difference < 0;
                    break;
            }

            return passed ? Fixed64.One : Fixed64.Zero;
        }

        /// <summary>
        ///     从载荷里读出公式源码。前面是两个字节的小端长度，后面是 UTF-8。
        /// </summary>
        /// <param name="payload">效果载荷。</param>
        /// <param name="offset">公式在载荷中的起点。前面的固定字段要先跳过。</param>
        /// <param name="source">公式源码。</param>
        /// <returns>长度完整时为 true。</returns>
        public static bool TryReadSource(byte[] payload, int offset, out string source)
        {
            source = string.Empty;
            if (payload == null || offset < 0 || payload.Length - offset < 2) return false;

            var length = payload[offset] | (payload[offset + 1] << 8);
            if (length < 0 || payload.Length - offset < 2 + length) return false;

            source = System.Text.Encoding.UTF8.GetString(payload, offset + 2, length);
            return true;
        }

        /// <summary>
        ///     编译并计算。源码没变时直接用已经编译的指令。
        /// </summary>
        /// <param name="source">公式源码。</param>
        /// <param name="context">正在执行的效果上下文。</param>
        /// <param name="value">定点结果。</param>
        /// <returns>算完时为 true。</returns>
        public static bool TryEvaluate(string source, in BuffEffectContext context, out Fixed64 value)
        {
            value = default;
            return TryCompile(source, out var program, out _) && program.Evaluate(in context, out value);
        }

        /// <summary>
        ///     把公式换成要写入属性的原始位。公式为空时沿用 <paramref name="fallback" />。
        ///     百分比通道和定点属性保留定点原值，布尔收成 0 或 1，整数丢掉小数。
        /// </summary>
        /// <param name="formula">公式源码。</param>
        /// <param name="fallback">没有公式时使用的原始位。</param>
        /// <param name="context">正在执行的效果上下文。</param>
        /// <param name="attribute">要写入的属性。</param>
        /// <param name="percent">百分比通道。结果按 Q32.32 原值存放。</param>
        /// <param name="bits">写入用的原始位。</param>
        /// <returns>可以写入时为 true。公式写了但算不出来时为 false。</returns>
        public static bool TryStoredBits(
            string formula,
            long fallback,
            in BuffEffectContext context,
            AttributeId attribute,
            bool percent,
            out long bits)
        {
            bits = fallback;
            if (string.IsNullOrWhiteSpace(formula)) return true;

            var compileStart = SpellDebug.Clock();
            var compiled = TryCompile(formula, out var program, out _);
            SpellDebug.Accumulate(ref SpellDebug.FormulaCompile, compileStart);
            if (!compiled) return false;

            var kindKnown = FormulaResults.TryGet(context.Request.BindingIndex, out var kind);
            var mask = program._units;
            if (!percent && !kindKnown) mask |= 1;

            var lookupBefore = SpellDebug.LookupTicks();
            var prepareStart = SpellDebug.Clock();
            context.PrepareFormula(mask, program._tags, out var units);
            SpellDebug.AccumulateExceptLookup(ref SpellDebug.FormulaPrepare, prepareStart, lookupBefore);
            var readBefore = SpellDebug.AttributeRead;
            var tagBefore = SpellDebug.FormulaTag;
            var evalStart = SpellDebug.Clock();
            var evaluated = program.Evaluate(in context, in units, out var value);
            SpellDebug.FormulaEval += SpellDebug.Clock() - evalStart
                - (SpellDebug.AttributeRead - readBefore)
                - (SpellDebug.FormulaTag - tagBefore);
            if (!evaluated) return false;

            if (percent)
            {
                bits = value.m_rawValue;
                return true;
            }

            if (kindKnown)
            {
                if (kind == AttributeValueKind.Fixed64)
                {
                    bits = value.m_rawValue;
                    return true;
                }

                if (kind == AttributeValueKind.Bool)
                {
                    bits = value.m_rawValue == 0 ? 0L : 1L;
                    return true;
                }

                bits = (long)value;
                return true;
            }

            AttributeSnapshot snapshot = default;
            var hasSnapshot = false;
            if (units.HasTarget)
            {
                var readStart = SpellDebug.Clock();
                hasSnapshot = context.TryReadUnitAttribute(units.Target, attribute, out snapshot);
                SpellDebug.AttributeRead += SpellDebug.Clock() - readStart;
            }

            if (hasSnapshot)
            {
                if (snapshot.ValueKind == AttributeValueKind.Fixed64)
                {
                    bits = value.m_rawValue;
                    return true;
                }

                if (snapshot.ValueKind == AttributeValueKind.Bool)
                {
                    bits = value.m_rawValue == 0 ? 0L : 1L;
                    return true;
                }
            }

            bits = (long)value;
            return true;
        }

        /// <summary>
        ///     按这次单位的布局取属性槽位。单位在、布局里没有该属性时整段公式为 0。
        ///     单位不在时这一项读数是 0，公式继续算。
        /// </summary>
        bool PrepareAttributeSlots(
            in BuffEffectContext context,
            in BuffEffectContext.FormulaUnits units,
            Span<int> slots,
            Span<byte> kinds)
        {
            for (var index = 0; index < _code.Length; index++)
            {
                slots[index] = -1;
                if (_code[index].Op != OpAttr || (_code[index].Arg >> 8) == UnitStack) continue;

                if (!TrySlot(in units, _code[index].Arg >> 8, out var entity)) continue;

                var readStart = SpellDebug.Clock();
                var found = context.TryAttributeSlot(_code[index].Id, entity, out var slot, out var kind);
                SpellDebug.Accumulate(ref SpellDebug.AttributeRead, readStart);
                if (!found) return false;

                slots[index] = slot;
                kinds[index] = (byte)kind;
            }

            return true;
        }

        /// <summary>
        ///     按已经解析的单位和取值读属性。高字节是单位，0 目标，1 来源。低字节是取值。
        ///     槽位来自这套单位布局的缓存。没有单位时这一项是 0。
        /// </summary>
        static Fixed64 ReadAttribute(
            in BuffEffectContext context,
            in BuffEffectContext.FormulaUnits units,
            in Instruction instruction,
            int slot,
            byte kindBits)
        {
            if (slot < 0 || !TrySlot(in units, instruction.Arg >> 8, out var entity)) return Fixed64.Zero;

            var readStart = SpellDebug.Clock();
            var bits = context.ReadAttributeBits(entity, slot, instruction.Arg & 0xFF);
            SpellDebug.Accumulate(ref SpellDebug.AttributeRead, readStart);
            return DecodeAttribute(bits, (AttributeValueKind)kindBits);
        }

        /// <summary>
        ///     用稳定编号的原始位找单位再读属性。单位不在时这一项是 0。
        ///     单位在、布局里没有该属性时返回 false，整段公式为 0。
        /// </summary>
        static bool TryReadAttributeId(
            in BuffEffectContext context,
            long rawId,
            ulong attributeId,
            int mode,
            out Fixed64 value)
        {
            value = Fixed64.Zero;
            var stableId = unchecked((ulong)rawId);
            if (stableId == 0 || !context.TryFindUnit(stableId, out var entity)) return true;

            var readStart = SpellDebug.Clock();
            var found = context.TryAttributeSlot(attributeId, entity, out var slot, out var kind);
            if (!found)
            {
                SpellDebug.Accumulate(ref SpellDebug.AttributeRead, readStart);
                return false;
            }

            var bits = context.ReadAttributeBits(entity, slot, mode);
            SpellDebug.Accumulate(ref SpellDebug.AttributeRead, readStart);
            value = DecodeAttribute(bits, kind);
            return true;
        }

        static Fixed64 DecodeAttribute(long bits, AttributeValueKind kind)
        {
            switch (kind)
            {
                case AttributeValueKind.Int32:
                case AttributeValueKind.Int64:
                    return (Fixed64)bits;
                case AttributeValueKind.Fixed64:
                    return Fixed64.FromRaw(bits);
                case AttributeValueKind.Bool:
                    return bits == 0 ? Fixed64.Zero : Fixed64.One;
                default:
                    return Fixed64.Zero;
            }
        }

        static Fixed64 ReadTag(
            in BuffEffectContext context,
            in BuffEffectContext.FormulaUnits units,
            int unit,
            ulong id)
        {
            if (!units.HasTags) return Fixed64.Zero;

            if (!TrySlot(in units, unit >> 8, out var entity)) return Fixed64.Zero;
            var mode = (TagMatch)(unit & 0xFF);
            if (!TagCatalog.IsHierarchy(mode)) mode = TagMatch.Downward;

            var tagStart = SpellDebug.Clock();
            var hasTag = context.UnitMatchesTag(entity, new TagId(id), mode, units.Tags);
            SpellDebug.Accumulate(ref SpellDebug.FormulaTag, tagStart);
            return hasTag ? Fixed64.One : Fixed64.Zero;
        }

        /// <summary>用稳定编号的原始位找单位再查标签。单位不在或没有目录时为 0。</summary>
        static Fixed64 ReadTagId(
            in BuffEffectContext context,
            in BuffEffectContext.FormulaUnits units,
            long rawId,
            int arg,
            ulong id)
        {
            if (!units.HasTags) return Fixed64.Zero;

            var stableId = unchecked((ulong)rawId);
            if (stableId == 0 || !context.TryFindUnit(stableId, out var entity)) return Fixed64.Zero;

            var mode = (TagMatch)(arg & 0xFF);
            if (!TagCatalog.IsHierarchy(mode)) mode = TagMatch.Downward;

            var tagStart = SpellDebug.Clock();
            var hasTag = context.UnitMatchesTag(entity, new TagId(id), mode, units.Tags);
            SpellDebug.Accumulate(ref SpellDebug.FormulaTag, tagStart);
            return hasTag ? Fixed64.One : Fixed64.Zero;
        }

        static int BuffNumber(BuffEffectRequest request, int field)
        {
            switch (field)
            {
                case 1: return request.OldStackCount;
                case 2: return request.Remain;
                case 3: return request.OldRemain;
                default: return request.StackCount;
            }
        }

        struct Instruction
        {
            public byte Op;
            public ushort Arg;
            public ulong Id;
        }

        sealed class Compiler
        {
            readonly List<Fixed64> _constants = new List<Fixed64>();
            readonly List<Instruction> _code = new List<Instruction>();
            string _error;
            int _maxStack;
            string _source;
            int _pos;
            int _stack;
            byte _units;
            bool _tags;
            string[] _eventFields = System.Array.Empty<string>();

            public static bool TryCompile(
                string source,
                string[] eventFields,
                out FormulaProgram program,
                out string error)
            {
                var compiler = new Compiler { _eventFields = eventFields ?? System.Array.Empty<string>() };
                if (!compiler.Compile(source ?? string.Empty))
                {
                    program = null;
                    error = compiler._error;
                    return false;
                }

                program = new FormulaProgram(
                    compiler._code.ToArray(),
                    compiler._constants.ToArray(),
                    compiler._maxStack,
                    compiler._units,
                    compiler._tags);
                error = null;
                return true;
            }

            bool Compile(string source)
            {
                _source = source;
                Skip();
                if (_pos >= _source.Length)
                {
                    Emit(OpConst, AddConstant(Fixed64.Zero), 0);
                    return true;
                }

                if (!ParseOr()) return false;

                Skip();
                if (_pos < _source.Length) return Fail("还有没读完的内容");

                return _error == null;
            }

            bool ParseOr()
            {
                if (!ParseAnd()) return false;

                while (true)
                {
                    Skip();
                    if (Peek() != '|') return true;

                    _pos++;
                    if (!ParseAnd()) return false;

                    Emit(OpOr, 0, 0);
                    _stack--;
                }
            }

            bool ParseAnd()
            {
                if (!ParseNot()) return false;

                while (true)
                {
                    Skip();
                    if (Peek() != '&') return true;

                    _pos++;
                    if (!ParseNot()) return false;

                    Emit(OpAnd, 0, 0);
                    _stack--;
                }
            }

            bool ParseNot()
            {
                Skip();
                if (Peek() != '!' || Peek(1) == '=') return ParseComparison();

                _pos++;
                if (!ParseNot()) return false;

                Emit(OpNot, 0, 0);
                return true;
            }

            bool ParseComparison()
            {
                Skip();
                var start = _pos;
                if (TryReadUnitOperand(out var left))
                {
                    Skip();
                    if (TryCompare(out var op))
                    {
                        if (op != OpEq && op != OpNe) return Fail("单位只能用 == 或 != 比较");

                        if (!TryReadUnitOperand(out var right)) return Fail("单位只能和单位比较");

                        _units |= (byte)((1 << left) | (1 << right));
                        Emit(OpSame, (ushort)(left | (right << 8)), 0);
                        if (op == OpNe) Emit(OpNot, 0, 0);

                        return true;
                    }

                    _pos = start;
                }

                if (!ParseSum()) return false;

                Skip();
                if (!TryCompare(out var opNum)) return true;

                if (TryReadUnitOperand(out _)) return Fail("单位只能和单位比较");

                if (!ParseSum()) return false;

                Emit(opNum, 0, 0);
                _stack--;
                return true;
            }

            bool TryCompare(out byte op)
            {
                var first = Peek();
                var second = Peek(1);
                if (first == '>' && second == '=')
                {
                    _pos += 2;
                    op = OpGe;
                    return true;
                }

                if (first == '<' && second == '=')
                {
                    _pos += 2;
                    op = OpLe;
                    return true;
                }

                if (first == '=' && second == '=')
                {
                    _pos += 2;
                    op = OpEq;
                    return true;
                }

                if (first == '!' && second == '=')
                {
                    _pos += 2;
                    op = OpNe;
                    return true;
                }

                if (first == '>')
                {
                    _pos++;
                    op = OpGt;
                    return true;
                }

                if (first == '<')
                {
                    _pos++;
                    op = OpLt;
                    return true;
                }

                op = 0;
                return false;
            }

            bool ParseSum()
            {
                if (!ParseTerm()) return false;

                while (true)
                {
                    Skip();
                    var op = Peek();
                    if (op != '+' && op != '-') return true;

                    _pos++;
                    if (!ParseTerm()) return false;

                    Emit(op == '+' ? OpAdd : OpSub, 0, 0);
                    _stack--;
                }
            }

            bool ParseTerm()
            {
                if (!ParseUnary()) return false;

                var percent = 0;
                while (true)
                {
                    Skip();
                    var op = Peek();
                    if (op == '%')
                    {
                        _pos++;
                        percent++;
                        continue;
                    }

                    if (op != '*' && op != '/') break;

                    _pos++;
                    if (!ParseUnary()) return false;

                    Emit(op == '*' ? OpMul : OpDiv, 0, 0);
                    _stack--;
                }

                while (percent-- > 0)
                {
                    Emit(OpConst, AddConstant((Fixed64)100), 0);
                    Emit(OpDiv, 0, 0);
                    _stack--;
                }

                return _error == null;
            }

            bool ParseUnary()
            {
                Skip();
                if (Peek() != '-') return ParsePrimary();

                _pos++;
                if (!ParseUnary()) return false;

                Emit(OpNeg, 0, 0);
                return true;
            }

            bool ParsePrimary()
            {
                Skip();
                var current = Peek();
                if (current == '(')
                {
                    _pos++;
                    if (!ParseOr()) return false;

                    Skip();
                    if (Peek() != ')') return Fail("缺少右括号");

                    _pos++;
                    return true;
                }

                if (current >= '0' && current <= '9') return ParseNumber();

                if (!FormulaElements.IsNameStart(current)) return Fail("这里需要数字、属性、标签或元素");

                var name = ReadName();
                if (name == "事件" || name == "event") return ParseEventField();

                if (name == "属性编号" || name == "attrId") return ParseAttributeId();

                if (name == "attr" || name == "属性") return ParseId(OpAttr);

                if (name == "tag" || name == "标签") return ParseId(OpTag);

                if (TryBuff(name, out var field))
                {
                    Emit(OpBuff, field, 0);
                    return true;
                }

                if (TryUnit(name, out var party))
                {
                    Emit(OpStable, party, 0);
                    return true;
                }

                if (!FormulaElements.TryIndex(name, out var index)) return Fail("没有元素 " + name);

                var argc = 0;
                Skip();
                if (Peek() == '(')
                {
                    _pos++;
                    Skip();
                    if (Peek() != ')')
                    {
                        while (true)
                        {
                            if (argc >= MaxArgs) return Fail("元素参数太多");

                            if (!ParseOr()) return false;

                            argc++;
                            Skip();
                            if (Peek() == ',')
                            {
                                _pos++;
                                continue;
                            }

                            break;
                        }
                    }

                    if (Peek() != ')') return Fail("缺少右括号");

                    _pos++;
                }

                Emit(OpCall, (ushort)argc, (ulong)index);
                _stack -= argc - 1;
                if (_stack > _maxStack) _maxStack = _stack;

                if (_stack > MaxStack) return Fail("公式嵌套太深");

                return true;
            }

            bool ParseEventField()
            {
                Skip();
                if (Peek() != '.') return Fail("事件字段要写成 事件.字段");

                _pos++;
                Skip();
                if (!FormulaElements.IsNameStart(Peek())) return Fail("事件字段要写成 事件.字段");

                var field = ReadName();
                var index = -1;
                for (var i = 0; i < _eventFields.Length; i++)
                {
                    if (_eventFields[i] != field) continue;

                    index = i;
                    break;
                }

                if (index < 0) return Fail("没有事件字段 " + field);

                Emit(OpEvent, (ushort)index, 0);
                return true;
            }

            bool ParseAttributeId()
            {
                Skip();
                if (Peek() != '(') return Fail("缺少左括号");

                _pos++;
                Skip();
                if (!TryUint(out var author)) return Fail("属性编号要写成 模组:本地");

                Skip();
                if (Peek() != ':') return Fail("属性编号要写成 模组:本地");

                _pos++;
                Skip();
                if (!TryUint(out var local)) return Fail("缺少本地编号");

                Skip();
                if (Peek() != ')') return Fail("缺少右括号");

                _pos++;
                var id = ((ulong)author << 32) | local;
                Emit(OpConst, AddConstant(Fixed64.FromRaw(unchecked((long)id))), 0);
                return true;
            }

            bool ParseNumber()
            {
                var start = _pos;
                var dot = false;
                while (_pos < _source.Length)
                {
                    var current = _source[_pos];
                    if (current >= '0' && current <= '9')
                    {
                        _pos++;
                        continue;
                    }

                    if (current == '.' && !dot)
                    {
                        dot = true;
                        _pos++;
                        continue;
                    }

                    break;
                }

                if (!TryNumber(_source, start, _pos, out var value)) return Fail("数字读不了");

                Emit(OpConst, AddConstant(value), 0);
                return true;
            }

            bool ParseId(byte op)
            {
                Skip();
                if (Peek() != '(') return Fail("缺少左括号");

                _pos++;
                Skip();
                var fromStack = !TryKeywordUnit(out var unit);
                if (fromStack && !ParseOr()) return false;

                Skip();
                if (Peek() != ',') return Fail(fromStack ? "稳定编号后面要有逗号" : "单位后面要有逗号");

                _pos++;
                Skip();
                if (!TryUint(out var author)) return Fail("缺少模组编号");

                Skip();
                if (Peek() != ':') return Fail("编号要写成 模组:本地");

                _pos++;
                Skip();
                if (!TryUint(out var local)) return Fail("缺少本地编号");

                Skip();
                ushort mode = op == OpTag ? (ushort)TagMatch.Downward : (ushort)0;
                if (Peek() == ',' && (op == OpAttr || op == OpTag))
                {
                    _pos++;
                    Skip();
                    if (!FormulaElements.IsNameStart(Peek()))
                        return Fail(op == OpTag ? "缺少匹配方式" : "缺少取值");

                    var parsed = op == OpTag
                        ? TryTagMatch(ReadName(), out mode)
                        : TryAttrMode(ReadName(), out mode);
                    if (!parsed)
                        return Fail(op == OpTag
                            ? "匹配方式要写精确、向上、向下或任意"
                            : "取值要写当前、基础、最终、基础最大或最终最大");

                    Skip();
                }

                if (Peek() != ')') return Fail("缺少右括号");

                _pos++;
                if (fromStack) unit = UnitStack;
                else _units |= (byte)(1 << unit);

                if (op == OpTag) _tags = true;

                Emit(op, (ushort)((unit << 8) | mode), ((ulong)author << 32) | local);
                if (fromStack && _error == null) _stack--;

                return _error == null;
            }

            /// <summary>目标或来源单独占第一个参数时走原来的单位位。后面不是逗号就交给式子。</summary>
            bool TryKeywordUnit(out ushort unit)
            {
                unit = 0;
                Skip();
                if (!FormulaElements.IsNameStart(Peek())) return false;

                var saved = _pos;
                var name = ReadName();
                if (!TryUnit(name, out unit))
                {
                    _pos = saved;
                    return false;
                }

                Skip();
                if (Peek() == ',') return true;

                _pos = saved;
                unit = 0;
                return false;
            }

            bool TryReadUnitOperand(out ushort unit)
            {
                unit = 0;
                Skip();
                if (!FormulaElements.IsNameStart(Peek())) return false;

                var saved = _pos;
                if (TryUnit(ReadName(), out unit)) return true;

                _pos = saved;
                return false;
            }

            static bool TryUnit(string name, out ushort unit)
            {
                switch (name)
                {
                    case "目标":
                    case "target":
                        unit = 0;
                        return true;
                    case "来源":
                    case "source":
                        unit = 1;
                        return true;
                    default:
                        unit = 0;
                        return false;
                }
            }

            static bool TryBuff(string name, out ushort field)
            {
                switch (name)
                {
                    case "层数":
                    case "stacks":
                        field = 0;
                        return true;
                    case "原层数":
                    case "oldStacks":
                        field = 1;
                        return true;
                    case "剩余":
                    case "remain":
                        field = 2;
                        return true;
                    case "原剩余":
                    case "oldRemain":
                        field = 3;
                        return true;
                    default:
                        field = 0;
                        return false;
                }
            }

            static bool TryTagMatch(string name, out ushort mode)
            {
                switch (name)
                {
                    case "精确":
                    case "exact":
                        mode = (ushort)TagMatch.Exact;
                        return true;
                    case "向上":
                    case "upward":
                        mode = (ushort)TagMatch.Upward;
                        return true;
                    case "向下":
                    case "downward":
                        mode = (ushort)TagMatch.Downward;
                        return true;
                    case "任意":
                    case "any":
                        mode = (ushort)TagMatch.Any;
                        return true;
                    default:
                        mode = 0;
                        return false;
                }
            }

            static bool TryAttrMode(string name, out ushort mode)
            {
                switch (name)
                {
                    case "当前":
                    case "current":
                    case "最终":
                    case "final":
                        mode = 0;
                        return true;
                    case "基础":
                    case "base":
                    case "基础最大":
                        mode = 1;
                        return true;
                    case "最终最大":
                    case "max":
                        mode = 2;
                        return true;
                    default:
                        mode = 0;
                        return false;
                }
            }

            bool TryUint(out uint value)
            {
                value = 0;
                if (Peek() < '0' || Peek() > '9') return false;

                var number = 0UL;
                while (Peek() >= '0' && Peek() <= '9')
                {
                    number = number * 10UL + (ulong)(Peek() - '0');
                    if (number > uint.MaxValue) return false;

                    _pos++;
                }

                value = (uint)number;
                return true;
            }

            string ReadName()
            {
                var start = _pos;
                _pos++;
                while (_pos < _source.Length && FormulaElements.IsNamePart(_source[_pos])) _pos++;

                return _source.Substring(start, _pos - start);
            }

            static bool TryNumber(string source, int start, int end, out Fixed64 value)
            {
                value = default;
                long whole = 0;
                long fraction = 0;
                var fractionDigits = 0;
                var dot = false;
                var digits = 0;
                for (var index = start; index < end; index++)
                {
                    var current = source[index];
                    if (current == '.')
                    {
                        if (dot || digits == 0) return false;

                        dot = true;
                        continue;
                    }

                    if (current < '0' || current > '9') return false;

                    digits++;
                    var digit = current - '0';
                    if (!dot)
                    {
                        if (whole > (long.MaxValue - digit) / 10) return false;

                        whole = whole * 10 + digit;
                    }
                    else if (fractionDigits < 6)
                    {
                        fraction = fraction * 10 + digit;
                        fractionDigits++;
                    }
                }

                if (digits == 0 || (dot && fractionDigits == 0)) return false;

                value = (Fixed64)whole;
                if (fractionDigits == 0) return true;

                var scale = 1;
                for (var index = 0; index < fractionDigits; index++) scale *= 10;

                value += (Fixed64)fraction / (Fixed64)scale;
                return true;
            }

            ushort AddConstant(Fixed64 value)
            {
                if (_constants.Count >= MaxConstants)
                {
                    Fail("常量太多");
                    return 0;
                }

                _constants.Add(value);
                return (ushort)(_constants.Count - 1);
            }

            void Emit(byte op, ushort arg, ulong id)
            {
                if (_code.Count >= MaxInstructions)
                {
                    Fail("公式太长");
                    return;
                }

                _code.Add(new Instruction
                {
                    Op = op,
                    Arg = arg,
                    Id = id
                });
                if (op == OpConst || op == OpAttr || op == OpTag || op == OpBuff || op == OpSame || op == OpEvent
                    || op == OpStable)
                {
                    _stack++;
                    if (_stack > _maxStack) _maxStack = _stack;

                    if (_stack > MaxStack) Fail("公式嵌套太深");
                }
            }

            void Skip()
            {
                while (_pos < _source.Length)
                {
                    var current = _source[_pos];
                    if (current != ' ' && current != '\t' && current != '\r' && current != '\n') return;

                    _pos++;
                }
            }

            char Peek()
            {
                return Peek(0);
            }

            char Peek(int offset)
            {
                var index = _pos + offset;
                return index < _source.Length ? _source[index] : '\0';
            }

            bool Fail(string message)
            {
                if (_error == null) _error = "公式第 " + (_pos + 1) + " 个字：" + message;

                return false;
            }
        }
    }
}
