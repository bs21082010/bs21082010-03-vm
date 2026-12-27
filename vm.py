#!/usr/bin/env python3
"""Tiny stack VM: stack ops, locals, calls/ret, comparisons, jumps, arrays, strings, disassembler."""

class VMError(RuntimeError): pass

class VM:
    def __init__(self, code, consts=None, trace=False):
        self.code = list(code)
        self.consts = list(consts or [])
        self.stack = []
        self.frames = []  # (ret_ip, base)
        self.ip = 0
        self.globals = {}
        self.mem = {}      # heap: addr -> value (lists/strings)
        self.halted = False
        self.output = []
        self.trace = trace
        self.steps = 0
    def push(self,v): self.stack.append(v)
    def pop(self):
        if not self.stack: raise VMError("stack underflow")
        return self.stack.pop()
    def step(self):
        op, arg = self.code[self.ip]; self.ip += 1
        if self.trace:
            print(f"{self.ip-1:04d} {op:<10} {str(arg):<10} stack={self.stack}")
        if op == "PUSH": self.push(arg)
        elif op == "PUSHCONST": self.push(self.consts[arg])
        elif op == "POP": self.pop()
        elif op == "DUP": self.push(self.stack[-1])
        elif op == "LOAD": self.push(self.globals.get(arg, 0))
        elif op == "STORE": self.globals[arg] = self.pop()
        elif op == "ADD": b=self.pop(); a=self.pop(); self.push(a+b)
        elif op == "SUB": b=self.pop(); a=self.pop(); self.push(a-b)
        elif op == "MUL": b=self.pop(); a=self.pop(); self.push(a*b)
        elif op == "DIV": b=self.pop(); a=self.pop(); self.push(a//b)
        elif op == "MOD": b=self.pop(); a=self.pop(); self.push(a%b)
        elif op == "NEG": self.push(-self.pop())
        elif op == "NOT": self.push(int(not self.pop()))
        elif op == "EQ": b=self.pop(); a=self.pop(); self.push(int(a==b))
        elif op == "NE": b=self.pop(); a=self.pop(); self.push(int(a!=b))
        elif op == "LT": b=self.pop(); a=self.pop(); self.push(int(a<b))
        elif op == "GT": b=self.pop(); a=self.pop(); self.push(int(a>b))
        elif op == "LE": b=self.pop(); a=self.pop(); self.push(int(a<=b))
        elif op == "GE": b=self.pop(); a=self.pop(); self.push(int(a>=b))
        elif op == "JMP": self.ip = arg
        elif op == "JZ":
            v=self.pop()
            if v == 0: self.ip = arg
        elif op == "JNZ":
            v=self.pop()
            if v != 0: self.ip = arg
        elif op == "CALL":
            # arg = (addr, nargs) or just addr; nargs passed via convention
            if isinstance(arg, tuple):
                addr, nargs = arg
            else:
                addr, nargs = arg, 0
            # collect args
            args = [self.pop() for _ in range(nargs)][::-1]
            self.frames.append((self.ip, len(self.stack)))
            # push args as locals (local_0..)
            for a in args: self.push(a)
            self.ip = addr
        elif op == "RET":
            ret = self.pop() if self.stack else None
            if not self.frames:
                self.halted=True; self.push(ret); return
            ret_ip, base = self.frames.pop()
            while len(self.stack) > base: self.stack.pop()
            self.push(ret)
            self.ip = ret_ip
        elif op == "LOADL": # load local by offset from frame base
            base = self.frames[-1][1] if self.frames else 0
            self.push(self.stack[base + arg])
        elif op == "STOREL":
            base = self.frames[-1][1] if self.frames else 0
            idx = base + arg
            val=self.pop()
            while len(self.stack) <= idx: self.stack.append(0)
            self.stack[idx]=val
        elif op == "NEWARR":
            n=self.pop(); arr=[0]*n; addr=len(self.mem); self.mem[addr]=arr; self.push(addr)
        elif op == "ARRGET":
            idx=self.pop(); addr=self.pop(); self.push(self.mem[addr][idx])
        elif op == "ARRSET":
            val=self.pop(); idx=self.pop(); addr=self.pop(); self.mem[addr][idx]=val
        elif op == "ARRLEN":
            addr=self.pop(); self.push(len(self.mem[addr]))
        elif op == "PRINT":
            v=self.pop(); self.output.append(v); print(v)
        elif op == "HALT":
            self.halted = True
        else:
            raise VMError(f"Unknown op {op}")
    def run(self, max_steps=200000):
        while not self.halted and 0 <= self.ip < len(self.code):
            self.step(); self.steps+=1
            if self.steps > max_steps: raise VMError("step limit exceeded")
        return self.output

def assemble(lines):
    code=[]; labels={}
    src=[]
    for raw in lines:
        line = raw.split(";")[0].strip()
        if not line: continue
        if line.endswith(":"):
            labels[line[:-1]] = len(src)
        else:
            src.append(line)
    for line in src:
        raw_parts = line.split(None, 1)
        op = raw_parts[0].upper()
        arg = None
        if len(raw_parts) > 1:
            a = raw_parts[1].strip()
            # CALL can be func,nargs
            if op == 'CALL' and ',' in a:
                name,n = [x.strip() for x in a.split(',',1)]
                arg = (name, int(n))
            elif ',' in a and op not in ('CALL',):
                # e.g. not expected, fallback
                a = a.replace(',', ' ').strip()
            if arg is None:
                a2 = a.strip()
                if a2.lstrip("-").isdigit(): arg = int(a2)
                elif a2.startswith("'") and a2.endswith("'"): arg = a2[1:-1]
                else: arg = a2
        code.append([op, arg])
    # resolve labels
    for ins in code:
        if isinstance(ins[1], str) and ins[0] in ("JMP","JZ","JNZ"):
            ins[1] = labels[ins[1]]
        if isinstance(ins[1], tuple) and isinstance(ins[1][0], str):
            ins[1] = (labels[ins[1][0]], ins[1][1])
        if isinstance(ins[1], str) and ins[0] == "CALL":
            ins[1] = (labels[ins[1]], 0)
    return [tuple(x) for x in code]

def disassemble(code):
    for i,(op,arg) in enumerate(code):
        print(f"{i:04d}  {op:<10} {'' if arg is None else arg}")

if __name__ == "__main__":
    # 1) factorial(6)
    fact = assemble("""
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
    """.strip().splitlines())
    print("== factorial ==")
    VM(fact).run()

    # 2) function call: sum(1..n) using CALL/RET with args
    # convention: caller pushes args, CALL label,nargs; callee sees locals at frame base
    sumprog = assemble("""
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
    """.strip().splitlines())
    print("== sum_to(10) ==")
    VM(sumprog).run()

    # 3) array: build [0..4] and sum
    arrprog = assemble("""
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
    """.strip().splitlines())
    print("== array sum ==")
    VM(arrprog).run()
    print("VM demo OK.")
