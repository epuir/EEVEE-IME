package ime.eevee;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;

/**
 * Standalone JVM checks, run from android/ with JDK 17:
 * javac -encoding UTF-8 -d build/vktest app/src/main/java/ime/eevee/VulkanProgram.java tools/VulkanProgramTest.java
 * java -cp build/vktest ime.eevee.VulkanProgramTest <ndk>/shader-tools/<host>/spirv-val
 */
public final class VulkanProgramTest {
    private final String validator;
    private int valid, invalid;

    private VulkanProgramTest(String validator) { this.validator=validator; }

    private void accept(String source) throws Exception {
        int[] words=VulkanProgram.compile(source);
        if (words[0]!=0x07230203 || words[1]!=0x10000 || words.length>8192 ||
                !Arrays.equals(words,VulkanProgram.compile(source))) throw new AssertionError("Bad module header");
        int functions=0, stores=0, blocks=0;
        for (int i=5;i<words.length;) {
            int opcode=words[i]&65535, n=words[i]>>>16;
            if (n==0 || i+n>words.length) throw new AssertionError("Broken instruction length");
            switch (opcode) {
                case 54 -> functions++;
                case 62 -> stores++;
                case 248 -> blocks++;
                case 11,12,14,15,16,17,19,22,23,30,32,33,43,56,59,61,71,72,79,80,81,
                     127,129,131,133,136,141,148,253 -> {}
                default -> throw new AssertionError("Unexpected instruction "+opcode);
            }
            i+=n;
        }
        if (functions!=1 || stores!=1 || blocks!=1) throw new AssertionError("Multiple blocks or stores");
        Path file=Files.createTempFile("eevee-program-", ".spv");
        try {
            ByteBuffer binary=ByteBuffer.allocate(words.length*4).order(ByteOrder.LITTLE_ENDIAN);
            binary.asIntBuffer().put(words);
            Files.write(file,binary.array());
            Process p=new ProcessBuilder(validator,"--target-env","vulkan1.0",file.toString())
                    .redirectErrorStream(true).start();
            byte[] report=p.getInputStream().readAllBytes();
            if (p.waitFor()!=0) throw new AssertionError(source+"\n"+new String(report));
        } finally {
            Files.deleteIfExists(file);
        }
        valid++;
    }

    private void reject(String source) {
        try { VulkanProgram.compile(source); }
        catch (IllegalArgumentException expected) {
            if (expected.getMessage()==null || expected.getMessage().isBlank()) throw new AssertionError("No reason");
            invalid++;
            return;
        }
        throw new AssertionError("Unexpectedly accepted "+source);
    }

    private void run() throws Exception {
        accept("vec2 p=(uv-0.5)*size/min(size.x,size.y); float wave=sin(length(p)*12.0-time);"
                +"return mix(vec3(0.1,0.3,0.5), vec3(0.9,0.5,0.1), 0.5+0.5*wave);");
        accept("// 玻璃\nvec4 c=vec4(uv.xy,tilt.yx);"
                +"/* 色彩 */ c += data.bgra; vec3 a=vec3(c.xy,c.w); a=a.yzx; return a*quality;");
        accept("float f=1e-2;f += 2.0f; f-=.35;f*=0.75;f/=1.;return vec3(+f,-f,.5f);");
        accept("return vec3(center*size+tilt,age*beat+quality-pressed)*data.rgb;");
        accept("return vec3(dot(uv,center),dot(1,2),distance(time,age))+length(beat);");
        accept("return normalize(cross(data.xyz,reflect(data.yzw,vec3(0,1,0))));");
        accept("return vec3(atan(uv.y,uv.x),distance(uv,center),length(uv));");
        accept("return vec3((1.0/(.000001+length(uv-center)))*vec2(.1,.2),0);");
        accept("return vec3(data.aabg.rbr);");
        accept("vec3 c=data.rgb;"+"c=c*c;".repeat(90)+"return c;");
        accept("vec2 p=uv*2.-1.;p+=sin(p.yx*6.+time)*.024;"
                +"return mix(vec3(.1,.2,.8),vec3(.3,.9,.98),.5+.5*cos(length(p)*22.0-time));");
        for (String fn:("abs sign floor ceil fract radians degrees sin cos tan asin acos atan exp log exp2 log2 "
                +"sqrt inversesqrt").split(" ")) {
            accept("return "+fn+"(data.xyz)+"+fn+"(.25);");
        }
        for (String fn:"min max step mod pow atan".split(" ")) {
            accept("return vec3("+fn+"(.25,uv),"+fn+"(time,1.0));");
        }
        for (String fn:"clamp mix smoothstep".split(" ")) {
            accept("return vec3("+fn+"(0.1,.95,uv),"+fn+"(.1,.95,beat));");
        }

        String color="return vec3(1);";
        String locals="";
        for (int i=0;i<48;i++) locals+="float a"+i+"=1.;";
        accept(locals+color);
        reject(locals+"float a48=2;"+color);
        accept(color+" ".repeat(4096-color.length()));
        reject(color+" ".repeat(4097-color.length()));
        accept("return vec3(1"+"+1".repeat(510)+");");
        reject("return vec3(1"+"+1".repeat(511)+");");
        accept("return vec3("+"(".repeat(30)+"1"+")".repeat(30)+");");
        reject("return vec3("+"(".repeat(31)+"1"+")".repeat(31)+");");
        accept("float f=0;"+"f=1;".repeat(95)+color);
        reject("float f=0;"+"f=1;".repeat(96)+color);

        for (String name:"uv size time beat center tilt quality age pressed data".split(" ")) {
            reject(name+"="+name+";"+color);
            reject("float "+name+"=0;"+color);
        }
        for (String bad:new String[]{null,"", " /*", "return 1;", "return vec4(1);", "return vec3(1)",
                color+color,"void main(){"+color+"}", "for(;;){}", "#extension x\n"+color,
                "sampler2D x;", "while(1){}", "discard;", "return vec3(texture(tex,uv));",
                "vec3 a=vec3(0); a.x=1;return a;", "float a=0;a=uv;"+color,
                "float a=2;float a=3;"+color,"float f;"+color, "float f=uv;"+color,
                "return vec3(data[0]);", "return vec3(uv.z);", "return vec3(data.xg);",
                "return vec3(time.x);", "return vec3(uv.xyxyx);", "return vec3(1e400);",
                "return vec3(uv+data);", "return vec3(1,uv,3);", "return vec3(uv);",
                "return vec3();", "return vec3(1,2,3,4,5);", "return pow(data.rgb);",
                "return vec3(dot(uv,data));", "return cross(uv,uv);", "return normalize(1);",
                "return vec3(atan(1,2,3));", "return vec3(0x07230203);", "return vec3(1+);",
                "return vec3(1);\0", "return vec3("+"-".repeat(1000)+"1);", "/*no end"+color}) reject(bad);
        System.out.println("PASS VulkanProgram: "+valid+" validated SPIR-V shaders, "+invalid+" rejections");
    }

    public static void main(String[] args) throws Exception {
        new VulkanProgramTest(args.length>0?args[0]:"spirv-val").run();
    }
}
