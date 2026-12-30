package ime.eevee;

import java.io.IOException;
import java.util.Locale;

import ime.eevee.TaskBook.Entry;

/** The offline designs use exactly the same format and renderer as model-generated designs. */
final class EffectDesigns {
    static final String[] NAMES = {"触点碎裂", "星河花雨"};
    static final String[] HINTS = {"点按碎裂，拖动冰纹", "拖出旋转花瓣"};
    private static final String[] EXAMPLES = {
            """
            {"title":"触点碎裂","background":["#081529","#233C60"],"layers":[
              {"shape":"crack","trigger":"follow","colors":["#F4FDFF","#97E5FF","#CEE5FF"],
               "count":11,"size":115,"endSize":127,"life":2.3,"speed":0,"spread":360,"glow":0.36},
              {"shape":"ring","trigger":"tap","colors":["#B6EEFF"],"count":1,"size":3,"endSize":76,
               "life":0.48,"speed":0,"opacity":0.65,"glow":0.7},
              {"shape":"shard","trigger":"tap","colors":["#8EE4FF","#FFFFFF","#83B8FD","#D8FDFF"],
               "count":29,"size":8,"endSize":1.6,"life":1.35,"speed":128,"gravity":113,
               "spin":218,"drag":1.15,"spread":360,"glow":0.18},
              {"shape":"spark","trigger":"both","colors":["#FFFFFF","#BEE5FF","#83F1F8"],
               "count":19,"size":2.1,"endSize":0.1,"life":0.72,"speed":147,"gravity":58,
               "spread":360,"glow":0.9,"drag":1.9},
              {"shape":"shard","trigger":"drag","colors":["#AFE6FF","#F1FDFF"],"count":4,
               "size":4,"endSize":0.2,"life":0.75,"speed":42,"gravity":87,"spin":172}
            ]}
            """,
            """
            {"title":"星河花雨","background":["#160F35","#582A59"],"layers":[
              {"shape":"dot","trigger":"auto","origin":"random","colors":["#FFEAB5","#B9A6FF"],
               "count":3,"interval":0.28,"life":4.2,"size":1.7,"endSize":0.2,"speed":9,"wave":5,"glow":0.95},
              {"shape":"petal","trigger":"auto","origin":"top","colors":["#FFCCEE","#DCA6FF","#FFA3BE"],
               "count":2,"interval":0.32,"life":8,"speed":58,"angle":83,"gravity":8,"spread":28,
               "size":4.7,"endSize":2.6,"wave":18,"spin":98,"opacity":0.75},
              {"shape":"petal","trigger":"both","colors":["#FFCCDE","#FFA8D7","#FCF3D7","#EDACFC"],
               "count":9,"life":1.65,"speed":94,"size":7.3,"endSize":0.3,"swirl":172,"spin":122,"glow":0.4},
              {"shape":"star","trigger":"both","colors":["#FFEDAE","#FDFFEF"],
               "count":6,"life":1.16,"size":3.3,"endSize":0.1,"speed":46,"swirl":-147,"spin":92,"glow":0.85},
              {"shape":"ring","trigger":"tap","colors":["#FFD4F5"],"count":1,"speed":0,
               "size":4,"endSize":61,"life":0.85,"glow":0.45,"opacity":0.72}
            ]}
            """
    };

    static Entry example(int index) {
        try {
            return TaskBook.preset(EffectProgram.parse(EXAMPLES[index]), index);
        } catch (IOException broken) {
            throw new IllegalStateException("Invalid bundled effect", broken);
        }
    }

    // Old wallpaper entries have generated IDs. Only upgrade an exact match of
    // the shipped design, keeping the entry's own title, tuning and identity.
    static EffectProgram restore(String source) throws IOException {
        EffectProgram saved = EffectProgram.parse(source);
        if (NAMES[0].equals(saved.title) && saved.source.equals(FracturePreset.OLD_SOURCE)) {
            return FracturePreset.CURRENT;
        }
        return saved;
    }

    private static final class FracturePreset {
        static final EffectProgram CURRENT = example(0).program;
        static final String OLD_SOURCE = CURRENT.source.replace("\"trigger\":\"follow\"", "\"trigger\":\"tap\"");
    }

    static int match(String text, boolean offline) {
        String words = text.trim().replaceAll("[<>＜＞。！!？?\\s]", "");
        for (int i = 0; i < NAMES.length; ++i) if (NAMES[i].equals(words)) return i;
        if (offline && words.matches("(我想|我要|请|帮我)?(让)?(屏幕)?(点击|点按|触摸)?(位置|处)?(出现)?(玻璃|冰晶)?碎裂(特效|效果)?")) return 0;
        return -1;
    }

    static boolean looksVisual(String text) {
        String words = text.toLowerCase(Locale.ROOT);
        if (words.contains("特效") || words.contains("动效")) return true;
        if (words.matches("(?s).*(python|shell|脚本|统计|计数|标准输入|文本处理).*")) return false;
        if (words.matches("(?s).*(传感器|摇一摇|摇晃|陀螺仪|加速度|光照|环境光|遮住|三轴|磁场|指南针|气压|音量|频谱|跟随音乐|跟着音乐|节拍|步数|镜头亮度|移动速度).*")) return true;
        return words.matches("(?s).*(效果|动画|跟手|屏幕|壁纸|触摸|手指|点击|轻点|拖动|滑动|粒子|碎裂|碎屏|玻璃|裂纹|"
                + "绽放|爆炸|烟花|星空|星轨|星河|流星|极光|闪电|光点|光圈|光晕|涟漪|花瓣|落叶|樱花|飘落|下雨|下雪|"
                + "气泡|爱心|发光|拖尾|火焰|喷泉|黑洞|水母|极光|光环|漩涡|涡旋|水波|涟漪|扭曲|流体|星云|"
                + "画一|绘制|画布|碰撞|游戏|闯关|关卡|重力|倾斜|投喂|鱼缸|水族箱|轨道|弹球|弹珠|物理模拟|养鱼|"
                + "立体|交互|着色器|3d|webgl|canvas|shader|animation|particles?|effect|wallpaper|fireworks?|shatter).*");
    }

    static String interaction(EffectProgram program) {
        boolean tap = false, drag = false;
        for (EffectProgram.Layer layer : program.layers) {
            tap |= layer.trigger.equals("tap") || layer.trigger.equals("both") || layer.trigger.equals("follow");
            drag |= layer.trigger.equals("drag") || layer.trigger.equals("both") || layer.trigger.equals("follow");
        }
        if (tap && drag) return "轻点或拖动体验";
        return tap ? "轻点画面体验" : drag ? "拖动画面体验" : "自动播放";
    }

    static String prompt(String request) {
        return "你在为伊布安卓端创作可交互的画布特效。根据用户要求原创构图和运动，用多层组合出细节，避免仅换颜色。"
                + "画布横竖屏自适应，预览约320×200。点哪出现用 tap 和 touch，主体跟手移动用 follow，沿途留痕用 drag，持续环境用 auto。"
                + "确保各层可见，不要输出代码或解释。\n" + EffectProgram.rules() + "\n创作需求\n" + request;
    }

    static Entry parse(String answer) throws IOException {
        String text = answer.trim();
        if (text.startsWith("```") && text.endsWith("```") && text.length() >= 6) {
            text = text.substring(3, text.length() - 3).trim().replaceFirst("(?i)^json\\s*", "");
        }
        return TaskBook.design(EffectProgram.parseGenerated(text));
    }
}
