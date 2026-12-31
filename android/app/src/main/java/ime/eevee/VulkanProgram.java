package ime.eevee;

import java.util.Arrays;
import java.util.HashMap;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * A bounded expression compiler, not a GLSL or SPIR-V import API.
 * Every result has one straight-line fragment entry point, read-only push
 * constants and a single opaque RGB output. Source never supplies opcodes,
 * addresses, binding indices or control flow. New values get fresh SSA ids.
 */
final class VulkanProgram {
    private static final int MAX_SOURCE=4096, MAX_LOCALS=48, MAX_DEPTH=32, MAX_OPS=512;
    private static final Pattern TOKEN=Pattern.compile(
            "[a-zA-Z_][a-zA-Z_0-9]*|(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)(?:[eE][+-]?[0-9]+)?[fF]?|[+*/-]=|[.()+*/=,;-]");
    private static final String[] INPUTS={"size","time","beat","center","tilt","quality","age","pressed",null,"data"};
    private static final int[] WIDTHS={2,1,1,2,2,1,1,1,1,4};
    private static final int[] OFFSETS={0,8,12,16,24,32,36,40,44,48};

    static int[] compile(String source) {
        if (source==null || source.length()>MAX_SOURCE)
            throw new IllegalArgumentException("Vulkan 片段源码为空或超过 "+MAX_SOURCE+" 个字符");
        return new VulkanProgram(source).program();
    }

    private final String source;
    private final Matcher lexer;
    private int cursor, position, depth, locals, operations;
    private String token;
    private final Map<String,Value> names=new HashMap<>();
    private final Map<Integer,Value> numbers=new HashMap<>();
    private final Words declarations=new Words(), body=new Words();
    private int next=1;
    private final int math=next++, main=next++, coord=next++, output=next++, block=next++;
    private final int[] types={0,next++,next++,next++,next++};

    private VulkanProgram(String source) {
        this.source=source;
        lexer=TOKEN.matcher(source);
    }

    private IllegalArgumentException error(String message) {
        return new IllegalArgumentException("Vulkan 片段第 "+(position+1)+" 个字符 · "+message);
    }

    private void advance() {
        for (;;) {
            while (cursor<source.length() && Character.isWhitespace(source.charAt(cursor))) cursor++;
            position=cursor;
            if (source.startsWith("//",cursor)) {
                while (cursor<source.length() && source.charAt(cursor)!='\n' && source.charAt(cursor)!='\r') cursor++;
            } else if (source.startsWith("/*",cursor)) {
                int end=source.indexOf("*/",cursor+2);
                if (end<0) throw error("注释未结束");
                cursor=end+2;
            } else break;
        }
        if (cursor==source.length()) { token=""; return; }
        if (!lexer.region(cursor,source.length()).lookingAt()) throw error("不支持的字符");
        cursor=lexer.end();
        if (cursor-position>64) throw error("名称或数值过长");
        token=lexer.group();
    }

    private boolean take(String expected) {
        if (!expected.equals(token)) return false;
        advance();
        return true;
    }

    private void require(String expected) {
        if (!take(expected)) throw error("需要 "+expected);
    }

    private boolean identifier() {
        return !token.isEmpty() && (token.charAt(0)=='_' || Character.isLetter(token.charAt(0)));
    }

    private static int width(String type) {
        return switch (type) {
            case "float" -> 1;
            case "vec2" -> 2;
            case "vec3" -> 3;
            case "vec4" -> 4;
            default -> 0;
        };
    }

    private int[] program() {
        prologue();
        advance();
        int statements=0;
        while (!take("return")) {
            if (++statements>96) throw error("语句过多");
            int declared=width(token);
            if (declared>0) advance();
            if (!identifier()) throw error("请声明变量或用 return vec3(...); 输出颜色");
            String name=token;
            Value previous=names.get(name);
            if (declared>0) {
                if (++locals>MAX_LOCALS) throw error("局部变量最多 "+MAX_LOCALS+" 个");
                if (previous!=null || width(name)>0 || name.startsWith("gl_") || builtin(name)!=0 ||
                        name.matches("return|if|else|for|while|do|void|in|out|uniform|layout|discard|main|dot|mod"))
                    throw error("变量名重复或保留");
            } else if (previous==null || readOnly(name)) throw error("只能给已声明的局部变量赋值");
            advance();
            String assignment=token;
            if (declared==0 && assignment.endsWith("=") && assignment.length()==2) advance();
            else require("=");
            Value result=expression(0);
            if (assignment.length()==2) result=binary(assignment.substring(0,1),previous,result);
            if (result.n!=(declared>0?declared:previous.n)) throw error("变量与表达式维度不一致");
            names.put(name,result);
            require(";");
        }
        Value rgb=expression(0);
        if (rgb.n!=3) throw error("最终颜色必须是 vec3");
        require(";");
        if (!token.isEmpty()) throw error("return 后不能有其他语句");
        Value rgba=op(80,4,rgb.id,constant(1).id);
        body.add(62,output,rgba.id); // OpStore
        body.add(253);              // OpReturn
        body.add(56);               // OpFunctionEnd
        return declarations.module(next,body);
    }

    private static boolean readOnly(String name) {
        if ("uv".equals(name)) return true;
        for (String input:INPUTS) if (name.equals(input)) return true;
        return false;
    }

    // Two precedence levels, left associative. Each nested group, call or
    // unary expression consumes one depth slot, even for invalid source.
    private Value expression(int minimum) {
        if (++depth>MAX_DEPTH) throw error("表达式嵌套过深");
        Value left;
        if (take("-")) left=negate(expression(3));
        else if (take("+")) left=expression(3);
        else if (take("(")) { left=expression(0); require(")"); }
        else if (identifier()) {
            String name=token;
            advance();
            left=take("(")?call(name):names.get(name);
            if (left==null) throw error("未知变量 "+name);
        } else {
            float number;
            try { number=Float.parseFloat(token); }
            catch (NumberFormatException invalid) { throw error("需要数值或表达式"); }
            if (!Float.isFinite(number)) throw error("常量必须是有限数");
            left=constant(number);
            advance();
        }
        while (take(".")) {
            left=swizzle(left,token);
            advance();
        }
        while (true) {
            int rank=switch (token) { case "+","-" -> 1; case "*","/" -> 2; default -> -1; };
            if (rank<minimum) break;
            String symbol=token;
            advance();
            left=binary(symbol,left,expression(rank+1));
        }
        depth--;
        return left;
    }

    private Value negate(Value x) { return op(127,x.n,x.id); }

    private Value swizzle(Value value,String field) {
        if (value.n==1 || field.isEmpty() || field.length()>4) throw error("需要有效的向量分量");
        String channels="xyzw".indexOf(field.charAt(0))>=0?"xyzw":"rgba";
        int[] args=new int[2+field.length()];
        args[0]=args[1]=value.id;
        for (int i=0;i<field.length();i++) {
            int index=channels.indexOf(field.charAt(i));
            if (index<0 || index>=value.n) throw error("分量越界或混用了 xyzw 与 rgba");
            args[2+i]=index;
        }
        return field.length()==1 ? op(81,1,value.id,args[2]) : op(79,field.length(),args);
    }

    private Value splat(Value x,int n) {
        if (x.n==n) return x;
        if (x.n!=1) throw error("向量维度不一致");
        int[] args=new int[n];
        Arrays.fill(args,x.id);
        return op(80,n,args);
    }

    private Value binary(String symbol,Value a,Value b) {
        int code=switch (symbol) {
            case "+" -> 129;
            case "-" -> 131;
            case "*" -> 133;
            case "/" -> 136;
            case "mod" -> 141;
            default -> throw error("不支持的运算符");
        };
        int n=Math.max(a.n,b.n);
        return op(code,n,splat(a,n).id,splat(b,n).id);
    }

    // Enumerants from GLSL.std.450. Only pure float arithmetic is exposed.
    private static int builtin(String name) {
        return switch (name) {
            case "abs" -> 4; case "sign" -> 6; case "floor" -> 8;
            case "ceil" -> 9; case "fract" -> 10; case "radians" -> 11;
            case "degrees" -> 12; case "sin" -> 13; case "cos" -> 14;
            case "tan" -> 15; case "asin" -> 16; case "acos" -> 17;
            case "atan" -> 18; case "pow" -> 26; case "exp" -> 27;
            case "log" -> 28; case "exp2" -> 29; case "log2" -> 30;
            case "sqrt" -> 31; case "inversesqrt" -> 32; case "min" -> 37;
            case "max" -> 40; case "clamp" -> 43; case "mix" -> 46;
            case "step" -> 48; case "smoothstep" -> 49; case "length" -> 66;
            case "distance" -> 67; case "cross" -> 68; case "normalize" -> 69;
            case "reflect" -> 71;
            default -> 0;
        };
    }

    private Value call(String name) {
        Value[] args=new Value[4];
        int count=0,n=0,total=0;
        do {
            if (count==4) throw error("最多允许 4 个函数参数");
            Value value=expression(0);
            args[count++]=value;
            n=Math.max(n,value.n);
            total+=value.n;
        } while (take(","));
        require(")");
        int type=width(name);
        if (type!=0) {
            if (count==1 && (args[0].n==type || args[0].n==1)) return splat(args[0],type);
            if (total!=type) throw error("构造向量的分量总数不匹配");
            int[] ids=new int[count];
            for (int i=0;i<count;i++) ids[i]=args[i].id;
            return op(80,type,ids);
        }
        int fn=builtin(name);
        if (fn==18 && count==2) fn=25; // atan(y,x)
        boolean dot=name.equals("dot"), mod=name.equals("mod");
        if (fn==0 && !dot && !mod) throw error("未知函数 "+name);
        int arity=switch (fn) {
            case 43,46,49 -> 3;
            case 0,25,26,37,40,48,67,68,71 -> 2;
            default -> 1;
        };
        if (count!=arity) throw error(name+" 参数数量不匹配");
        if (mod) return binary("mod",args[0],args[1]);
        if (dot || fn>=66) {
            for (int i=0;i<count;i++) if (args[i].n!=n) throw error(name+" 需要同维度的参数");
            if (fn==68 && n!=3) throw error("cross 要求两个 vec3");
            if (dot) return n==1?binary("*",args[0],args[1]):op(148,1,args[0].id,args[1].id);
            if (n==1 && (fn==69 || fn==71)) throw error(name+" 需要向量");
        }
        int[] ids=new int[count+2];
        ids[0]=math;
        ids[1]=fn;
        for (int i=0;i<count;i++) ids[i+2]=splat(args[i],n).id;
        return op(12,fn==66 || fn==67?1:n,ids);
    }

    private static final class Value {
        final int n,id;
        Value(int n,int id) { this.n=n; this.id=id; }
    }

    private Value constant(float x) {
        int bits=Float.floatToIntBits(x);
        Value existing=numbers.get(bits);
        if (existing!=null) return existing;
        Value value=new Value(1,next++);
        declarations.add(43,types[1],value.id,bits);
        numbers.put(bits,value);
        return value;
    }

    private Value op(int opcode,int n,int... args) {
        if (++operations>MAX_OPS) throw error("计算量超过 "+MAX_OPS+" 条指令");
        Value out=new Value(n,next++);
        body.result(opcode,types[n],out.id,args);
        return out;
    }

    private void prologue() {
        int voidType=next++, signature=next++, inputPtr=next++, outputPtr=next++;
        int state=next++, pushPtr=next++;
        Words d=declarations;
        d.add(17,1); // Shader capability
        d.add(11,math,0x4c534c47,0x6474732e,0x3035342e,0); // "GLSL.std.450"
        d.add(14,0,1); // Logical GLSL450
        d.add(15,4,main,0x6e69616d,0,coord,output); // Fragment "main"
        d.add(16,main,7); // OriginUpperLeft
        d.add(71,coord,11,15); // BuiltIn FragCoord
        d.add(71,output,30,0); // Location 0
        d.add(71,state,2); // Block
        for (int i=0;i<OFFSETS.length;i++) d.add(72,state,i,35,OFFSETS[i]);
        d.add(19,voidType);
        d.add(33,signature,voidType);
        d.add(22,types[1],32);
        for (int i=2;i<=4;i++) d.add(23,types[i],types[1],i);
        int[] members=new int[WIDTHS.length+1];
        members[0]=state;
        for (int i=0;i<WIDTHS.length;i++) members[1+i]=types[WIDTHS[i]];
        d.add(30,members); // State uses the same 64-byte layout as backdrop.c
        d.add(32,pushPtr,9,state);
        d.add(32,inputPtr,1,types[4]);
        d.add(32,outputPtr,3,types[4]);
        d.add(59,pushPtr,block,9);
        d.add(59,inputPtr,coord,1);
        d.add(59,outputPtr,output,3);
        body.add(54,voidType,main,0,signature);
        body.add(248,next++);
        int push=next++;
        body.add(61,state,push,block);
        for (int i=0;i<INPUTS.length;i++) if (INPUTS[i]!=null)
            names.put(INPUTS[i],op(81,WIDTHS[i],push,i));
        Value frag=op(61,4,coord);
        names.put("uv",binary("/",swizzle(frag,"xy"),names.get("size")));
        operations=0;
    }

    private static final class Words {
        private int[] data=new int[128];
        private int length;
        void add(int opcode,int... args) {
            put(((args.length+1)<<16)|opcode);
            for (int x:args) put(x);
        }
        void result(int opcode,int type,int id,int[] args) {
            put(((args.length+3)<<16)|opcode);
            put(type);
            put(id);
            for (int x:args) put(x);
        }
        private void put(int x) {
            if (length==data.length) data=Arrays.copyOf(data,length*2);
            data[length++]=x;
        }
        int[] module(int bound,Words code) {
            int size=5+length+code.length;
            if (size>8192) throw new IllegalArgumentException("Vulkan 片段编译结果超过 32 KiB");
            int[] module=new int[size];
            module[0]=0x07230203;
            module[1]=0x00010000;
            module[3]=bound;
            System.arraycopy(data,0,module,5,length);
            System.arraycopy(code.data,0,module,5+length,code.length);
            return module;
        }
    }
}
