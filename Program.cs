using System.Globalization;
using System.Text;

namespace App;

public class VMError : Exception
{
    public VMError(string message) : base(message) { }
}

public record Instr(string Op, object Arg);
public record CallTarget(int Addr, int NArgs);
public record Frame(int RetIp, int Base);

/// <summary>Stack-based virtual machine with globals, frames, heap arrays and a disassembler.</summary>
public class VM
{
    public List<Instr> Code;
    public List<object> Consts;
    public List<object> Stack = new();
    public List<Frame> Frames = new();
    public int Ip;
    public Dictionary<string, object> Globals = new();
    public Dictionary<int, List<object>> Mem = new();
    public bool Halted;
    public List<object> Output = new();
    public bool Trace;
    public int Steps;

    public VM(IEnumerable<Instr> code, IEnumerable<object> consts = null, bool trace = false)
    {
        Code = code.ToList();
        Consts = consts?.ToList() ?? new List<object>();
        Trace = trace;
    }

    public static long ToInt(object v) => v switch
    {
        long n => n,
        int n => n,
        _ => throw new VMError($"Expected integer, got {Format(v)}")
    };

    private static int ToIdx(object v) => checked((int)ToInt(v));

    public static string Format(object v) => v switch
    {
        null => "None",
        string s => s,
        long n => n.ToString(CultureInfo.InvariantCulture),
        int n => n.ToString(CultureInfo.InvariantCulture),
        _ => v.ToString()
    };

    private static string Repr(object v) => v is string s ? "'" + s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n") + "'" : Format(v);

    private static string ReprList(List<object> items) => "[" + string.Join(", ", items.Select(Repr)) + "]";

    public void Push(object v) => Stack.Add(v);

    public object Pop()
    {
        if (Stack.Count == 0) throw new VMError("stack underflow");
        object v = Stack[^1];
        Stack.RemoveAt(Stack.Count - 1);
        return v;
    }

    private static bool Truthy(object v) => v switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        _ => ToInt(v) != 0
    };

    private static int Compare(object a, object b)
    {
        if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
        return ToInt(a).CompareTo(ToInt(b));
    }

    private static long FloorDiv(long a, long b)
    {
        long q = a / b;
        if (a % b != 0 && ((a < 0) != (b < 0))) q--;
        return q;
    }

    private static long FloorMod(long a, long b)
    {
        long r = a % b;
        if (r != 0 && ((r < 0) != (b < 0))) r += b;
        return r;
    }

    public void Step()
    {
        var ins = Code[Ip];
        string op = ins.Op;
        object arg = ins.Arg;
        int curIp = Ip;
        Ip++;
        if (Trace)
            Console.WriteLine($"{curIp:0000} {op,-10} {(arg == null ? "" : Format(arg)),-10} stack={ReprList(Stack)}");

        switch (op)
        {
            case "PUSH": Push(arg); break;
            case "PUSHCONST": Push(Consts[ToIdx(arg)]); break;
            case "POP": Pop(); break;
            case "DUP": Push(Stack[^1]); break;
            case "LOAD": Push(Globals.GetValueOrDefault((string)arg, 0L)); break;
            case "STORE": Globals[(string)arg] = Pop(); break;
            case "ADD":
            {
                object b = Pop(), a = Pop();
                if (a is string || b is string) Push(Format(a) + Format(b));
                else Push(ToInt(a) + ToInt(b));
                break;
            }
            case "SUB": { long b = ToInt(Pop()), a = ToInt(Pop()); Push(a - b); break; }
            case "MUL": { long b = ToInt(Pop()), a = ToInt(Pop()); Push(a * b); break; }
            case "DIV": { long b = ToInt(Pop()), a = ToInt(Pop()); Push(FloorDiv(a, b)); break; }
            case "MOD": { long b = ToInt(Pop()), a = ToInt(Pop()); Push(FloorMod(a, b)); break; }
            case "NEG": Push(-ToInt(Pop())); break;
            case "NOT": Push(Truthy(Pop()) ? 0L : 1L); break;
            case "EQ": { object b = Pop(), a = Pop(); Push(Equals(a, b) ? 1L : 0L); break; }
            case "NE": { object b = Pop(), a = Pop(); Push(!Equals(a, b) ? 1L : 0L); break; }
            case "LT": { object b = Pop(), a = Pop(); Push(Compare(a, b) < 0 ? 1L : 0L); break; }
            case "GT": { object b = Pop(), a = Pop(); Push(Compare(a, b) > 0 ? 1L : 0L); break; }
            case "LE": { object b = Pop(), a = Pop(); Push(Compare(a, b) <= 0 ? 1L : 0L); break; }
            case "GE": { object b = Pop(), a = Pop(); Push(Compare(a, b) >= 0 ? 1L : 0L); break; }
            case "JMP": Ip = ToIdx(arg); break;
            case "JZ": { object v = Pop(); if (v is long n && n == 0) Ip = ToIdx(arg); break; }
            case "JNZ": { object v = Pop(); if (!(v is long n && n == 0)) Ip = ToIdx(arg); break; }
            case "CALL":
            {
                var target = arg is CallTarget ct ? ct : new CallTarget(ToIdx(arg), 0);
                var callArgs = new List<object>();
                for (int i = 0; i < target.NArgs; i++) callArgs.Add(Pop());
                callArgs.Reverse();
                Frames.Add(new Frame(Ip, Stack.Count));
                foreach (object a in callArgs) Push(a);
                Ip = target.Addr;
                break;
            }
            case "RET":
            {
                object ret = Stack.Count > 0 ? Pop() : null;
                if (Frames.Count == 0)
                {
                    Halted = true;
                    Push(ret);
                    return;
                }
                var frame = Frames[^1];
                Frames.RemoveAt(Frames.Count - 1);
                while (Stack.Count > frame.Base) Stack.RemoveAt(Stack.Count - 1);
                Push(ret);
                Ip = frame.RetIp;
                break;
            }
            case "LOADL":
            {
                int baseIdx = Frames.Count > 0 ? Frames[^1].Base : 0;
                Push(Stack[baseIdx + ToIdx(arg)]);
                break;
            }
            case "STOREL":
            {
                int baseIdx = Frames.Count > 0 ? Frames[^1].Base : 0;
                int idx = baseIdx + ToIdx(arg);
                object val = Pop();
                while (Stack.Count <= idx) Stack.Add(0L);
                Stack[idx] = val;
                break;
            }
            case "NEWARR":
            {
                int n = checked((int)ToInt(Pop()));
                var arr = Enumerable.Repeat<object>(0L, n).ToList();
                int addr = Mem.Count;
                Mem[addr] = arr;
                Push((long)addr);
                break;
            }
            case "ARRGET":
            {
                int idx = checked((int)ToInt(Pop()));
                int addr = checked((int)ToInt(Pop()));
                Push(Mem[addr][idx]);
                break;
            }
            case "ARRSET":
            {
                object val = Pop();
                int idx = checked((int)ToInt(Pop()));
                int addr = checked((int)ToInt(Pop()));
                Mem[addr][idx] = val;
                break;
            }
            case "ARRLEN":
            {
                int addr = checked((int)ToInt(Pop()));
                Push((long)Mem[addr].Count);
                break;
            }
            case "PRINT":
            {
                object v = Pop();
                Output.Add(v);
                Console.WriteLine(Format(v));
                break;
            }
            case "HALT": Halted = true; break;
            default: throw new VMError($"Unknown op {op}");
        }
    }

    public List<object> Run(int maxSteps = 200000)
    {
        while (!Halted && Ip >= 0 && Ip < Code.Count)
        {
            Step();
            Steps++;
            if (Steps > maxSteps) throw new VMError("step limit exceeded");
        }
        return Output;
    }
}

public static class Assembler
{
    public static List<Instr> Assemble(IEnumerable<string> lines)
    {
        var code = new List<Instr>();
        var labels = new Dictionary<string, int>();
        var src = new List<string>();
        foreach (string raw in lines)
        {
            string line = raw.Split(';')[0].Trim();
            if (line.Length == 0) continue;
            if (line.EndsWith(':')) labels[line[..^1]] = src.Count;
            else src.Add(line);
        }

        foreach (string line in src)
        {
            var parts = line.Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
            string op = parts[0].ToUpperInvariant();
            object arg = null;
            if (parts.Length > 1)
            {
                string a = parts[1].Trim();
                if (op == "CALL" && a.Contains(','))
                {
                    var cp = a.Split(',', 2);
                    arg = (cp[0].Trim(), int.Parse(cp[1].Trim(), CultureInfo.InvariantCulture));
                }
                else
                {
                    if (a.Contains(',')) a = a.Replace(',', ' ').Trim();
                    if (long.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) arg = n;
                    else if (a.Length >= 2 && a[0] == '\'' && a[^1] == '\'') arg = a[1..^1];
                    else arg = a;
                }
            }
            code.Add(new Instr(op, arg));
        }

        for (int i = 0; i < code.Count; i++)
        {
            var ins = code[i];
            if (ins.Arg is string label && ins.Op is "JMP" or "JZ" or "JNZ")
                code[i] = ins with { Arg = (long)labels[label] };
            else if (ins.Arg is ValueTuple<string, int> named)
                code[i] = ins with { Arg = new CallTarget(labels[named.Item1], named.Item2) };
            else if (ins.Arg is string callLabel && ins.Op == "CALL")
                code[i] = ins with { Arg = new CallTarget(labels[callLabel], 0) };
        }
        return code;
    }

    public static void Disassemble(IEnumerable<Instr> code)
    {
        int i = 0;
        foreach (var (op, arg) in code)
            Console.WriteLine($"{i++:0000}  {op,-10} {(arg == null ? "" : VM.Format(arg))}");
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        var fact = Assembler.Assemble("""
            PUSH 6
            STORE n
            PUSH 1
            STORE res
        loop:
            LOAD n
            PUSH 1
            LT
            JNZ done
            LOAD res
            LOAD n
            MUL
            STORE res
            LOAD n
            PUSH 1
            SUB
            STORE n
            JMP loop
        done:
            LOAD res
            PRINT
            HALT
""".Split('\n'));
        Console.WriteLine("== factorial ==");
        new VM(fact).Run();

        var sumprog = Assembler.Assemble("""
            PUSH 10
            CALL sum_to,1
            PRINT
            HALT
        sum_to:
            ; local 0 = n
            LOADL 0
            STORE n
            PUSH 0
            STORE acc
        sloop:
            LOAD n
            PUSH 0
            LE
            JNZ sdone
            LOAD acc
            LOAD n
            ADD
            STORE acc
            LOAD n
            PUSH 1
            SUB
            STORE n
            JMP sloop
        sdone:
            LOAD acc
            RET
""".Split('\n'));
        Console.WriteLine("== sum_to(10) ==");
        new VM(sumprog).Run();

        var arrprog = Assembler.Assemble("""
            PUSH 5
            NEWARR
            STORE arr
            PUSH 0
            STORE i
        fill:
            LOAD i
            PUSH 5
            GE
            JNZ fdone
            LOAD arr
            LOAD i
            LOAD i
            PUSH 10
            MUL
            ARRSET
            LOAD i
            PUSH 1
            ADD
            STORE i
            JMP fill
        fdone:
            PUSH 0
            STORE s
            PUSH 0
            STORE i
        sumloop:
            LOAD i
            PUSH 5
            GE
            JNZ sumdone
            LOAD s
            LOAD arr
            LOAD i
            ARRGET
            ADD
            STORE s
            LOAD i
            PUSH 1
            ADD
            STORE i
            JMP sumloop
        sumdone:
            LOAD s
            PRINT
            HALT
""".Split('\n'));
        Console.WriteLine("== array sum ==");
        new VM(arrprog).Run();
        Console.WriteLine("VM demo OK.");
        return 0;
    }
}
