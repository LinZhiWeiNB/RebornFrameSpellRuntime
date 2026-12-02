using System;
using System.Collections.Generic;
using FixedMathSharp;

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

        static readonly Dictionary<string, FormulaProgram> Cache =
            new Dictionary<string, FormulaProgram>(StringComparer.Ordinal);

        readonly Instruction[] _code;
        readonly Fixed64[] _constants;
        readonly int _maxStack;

        FormulaProgram(Instruction[] code, Fixed64[] constants, int maxStack)
        {
            _code = code;
            _constants = constants;
            _maxStack = maxStack;
        }

        /// <summary>
        ///     编译公式。空公式得到 0。同一段源码只编译一次。
        /// </summary>
        /// <param name="source">公式源码。</param>
        /// <param name="program">编译结果。</param>
        /// <param name="error">失败原因。</param>
        /// <returns>可以计算时为 true。</returns>
        public static bool TryCompile(string source, out FormulaProgram program, out string error)
        {
            program = null;
            var text = source ?? string.Empty;
            if (Cache.TryGetValue(text, out program))
            {
                error = null;
                return true;
            }

            FormulaElements.CollectLoaded();
            if (!Compiler.TryCompile(text, out program, out error)) return false;

            Cache[text] = program;
            return true;
        }

        /// <summary>
        ///     用效果目标上的属性和标签计算结果。除以 0 时失败。
        /// </summary>
        /// <param name="context">正在执行的效果上下文。</param>
        /// <param name="value">定点结果。</param>
        /// <returns>算完时为 true。</returns>
        public bool Evaluate(in BuffEffectContext context, out Fixed64 value)
        {
            value = default;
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
                        stack[top++] = ReadAttribute(in context, instruction.Id);
                        break;
                    case OpTag:
                        stack[top++] = context.HasTag(new TagId(instruction.Id)) ? Fixed64.One : Fixed64.Zero;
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

            if (!TryEvaluate(formula, in context, out var value)) return false;

            if (percent)
            {
                bits = value.m_rawValue;
                return true;
            }

            if (context.TryReadAttribute(attribute, out var snapshot))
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

        static Fixed64 ReadAttribute(in BuffEffectContext context, ulong id)
        {
            if (!context.TryReadAttribute(new AttributeId(id), out var snapshot)) return Fixed64.Zero;

            switch (snapshot.ValueKind)
            {
                case AttributeValueKind.Int32:
                case AttributeValueKind.Int64:
                    return (Fixed64)snapshot.CurrentBits;
                case AttributeValueKind.Fixed64:
                    return Fixed64.FromRaw(snapshot.CurrentBits);
                case AttributeValueKind.Bool:
                    return snapshot.CurrentBits == 0 ? Fixed64.Zero : Fixed64.One;
                default:
                    return Fixed64.Zero;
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

            public static bool TryCompile(string source, out FormulaProgram program, out string error)
            {
                var compiler = new Compiler();
                if (!compiler.Compile(source ?? string.Empty))
                {
                    program = null;
                    error = compiler._error;
                    return false;
                }

                program = new FormulaProgram(
                    compiler._code.ToArray(),
                    compiler._constants.ToArray(),
                    compiler._maxStack);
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

                if (!ParseExpression()) return false;

                Skip();
                if (_pos < _source.Length) return Fail("还有没读完的内容");

                return _error == null;
            }

            bool ParseExpression()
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
                    if (!ParseExpression()) return false;

                    Skip();
                    if (Peek() != ')') return Fail("缺少右括号");

                    _pos++;
                    return true;
                }

                if (current >= '0' && current <= '9') return ParseNumber();

                if (!FormulaElements.IsNameStart(current)) return Fail("这里需要数字、属性、标签或元素");

                var name = ReadName();
                if (name == "attr" || name == "属性") return ParseId(OpAttr);

                if (name == "tag" || name == "标签") return ParseId(OpTag);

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

                            if (!ParseExpression()) return false;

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
                if (!TryUint(out var author)) return Fail("缺少模组编号");

                Skip();
                if (Peek() != ':') return Fail("编号要写成 模组:本地");

                _pos++;
                Skip();
                if (!TryUint(out var local)) return Fail("缺少本地编号");

                Skip();
                if (Peek() != ')') return Fail("缺少右括号");

                _pos++;
                Emit(op, 0, ((ulong)author << 32) | local);
                return true;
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
                if (op == OpConst || op == OpAttr || op == OpTag)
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
                return _pos < _source.Length ? _source[_pos] : '\0';
            }

            bool Fail(string message)
            {
                if (_error == null) _error = "公式第 " + (_pos + 1) + " 个字：" + message;

                return false;
            }
        }
    }
}
