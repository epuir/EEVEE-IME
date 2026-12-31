package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.Shader;
import android.view.View;

/** Small, static illustrations for the terminal gallery. */
final class TerminalCover extends View {
    private final String key;
    private Bitmap cover;

    public TerminalCover(Context context) {
        this(context, "prism");
    }

    TerminalCover(Context context, String key) {
        super(context);
        this.key = key;
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
    }

    @Override protected void onSizeChanged(int w, int h, int oldW, int oldH) {
        cover = null;
        if (w <= 0 || h <= 0) return;
        cover = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        // Keep the subject at the centre of a 200 x 100 scene. Wide cards reveal more scenery.
        Canvas canvas = new Canvas(cover);
        canvas.translate(w / 2f - h, 0);
        canvas.scale(h / 100f, h / 100f);
        new Scene(canvas).draw(key);
    }

    @Override protected void onDraw(Canvas canvas) {
        if (cover != null) canvas.drawBitmap(cover, 0f, 0f, null);
    }

    private static final class Scene {
        private final Canvas c;
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.DITHER_FLAG);
        private final Path path = new Path();

        Scene(Canvas canvas) { c = canvas; }

        void draw(String key) {
            switch (key) {
                case "speech":
                    sky(0xff391c26,0xff853f36,0xffca7849);
                    dot(100,52,40,0x23ffb867);dot(100,52,32,0x44ffc375);
                    for(int n=0;n<27;n++){
                        float h=4+(float)(1+Math.cos((n-13)*1.46))*Math.max(2,21-Math.abs(n-13)*1.5f);
                        box(20+n*6,50-h/2,3,h,1.5f,0xffffda9f);
                    }
                    shape(0xfffcceb0,69,26,96,34,99,37,99,82,91,77,69,71);
                    shape(0xffffedcf,131,26,104,34,101,37,101,82,109,77,131,71);
                    shape(0xffbc4937,118,30,125,28,125,54,121,51,118,55);
                    break;
                case "auto-voice":
                    sky(0xff092635,0xff15605f);
                    for(int n=0;n<25;n++){
                        float h=5+(float)(1+Math.sin(n*1.63))*13;
                        box(14+n*7,50-h/2,3,h,1.5f,0xb481e5c7);
                    }
                    dot(100,50,37,0xff183e45);dot(100,50,33,0xffffe9bd);
                    dot(100,50,30,0xff173b4a);
                    for(int n=0;n<12;n++)dot((float)(100+25*Math.cos(Math.PI*n/6)),(float)(50+25*Math.sin(Math.PI*n/6)),1,0xfff6dbaf);
                    box(98,32,4,20,2,0xffffd68d);box(98,48,17,4,2,0xff98ead9);
                    dot(100,50,3,0xffffbc6a);
                    break;
                case "auto-focus":
                    sky(0xff111830,0xff333964);
                    for(int i=0;i<45;i++)dot(i*83%252-26,i*37%100,.65f,0x88eaedff);
                    dot(100,50,39,0xffffc681); dot(100,50,36,0xff252e52);
                    for(int i=0;i<48;i++){
                        double a=Math.PI*i/24;
                        dot((float)(100+31*Math.cos(a)),(float)(50+31*Math.sin(a)),.7f,0x99d8e6fa);
                    }
                    dot(100,50,18,0xffffd69d);dot(107,43,16,0xff252e52);
                    dot(113,38,2,0xff9eebd2);
                    break;
                case "auto-power":
                    sky(0xff154a49,0xff0f3139);
                    box(58,26,80,48,12,0xffc7f2d5);box(140,42,5,16,2,0xffc7f2d5);
                    box(61,29,74,42,9,0xff174545);
                    for(int n=0;n<4;n++)box(66+n*17,34,13,32,4,n<3?0xffa9efd4:0x446fb9a5);
                    break;
                case "runtime": tide(); break;
                case "glass":
                    sky(0xff111237,0xff1e609c,0xff3de2db);
                    for (int n=0;n<4;n++) {
                        float r=42-8*n;
                        oval(101,62,r*1.81f,r*.74f,0x6675e7ff);
                        oval(101,62,r*1.81f-1.8f,r*.74f-1.2f,0xff2766a1);
                    }
                    ball(100,43,29,0xffeaffff,0x995cf6ff,0xff31206e);
                    dot(92,30,3.4f,0xfff4ffff);
                    sparkle(126,26,9,0xffc7fcff);
                    break;
                case "city":
                    sky(0xff171846,0xff8a5486,0xffff9a6a);
                    dot(131,45,25,0xffffcb89);
                    for(int i=0;i<17;i++){
                        float x=i*16-35,y=29+Math.abs(i-7)*3+(i*17%25);
                        box(x,y,16,90,0,0xff433365);
                        box(x+9,y,7,90,0,0xff272845);
                        for(int k=0;k<9;k++) if((k+i)%3!=0) box(x+2,y+4+k*5,4,1,0,0xffffbb83);
                    }
                    shape(0xff171b3e,-34,89,75,77,115,83,167,70,245,84,245,105,-34,105);
                    for (int i=0;i<9;i++)box(15+i*21,91,13,1,0,0xff83e8ff);
                    break;
                case "tide":
                    sky(0xff0a123b,0xff3e5196,0xffeb927d);
                    dot(126,35,19,0xffffebce);
                    sparkle(72,28,6,0xff7ae7ff);
                    box(-28,61,260,55,0,0xff164064);
                    for (int n=0;n<10;n++) {
                        float w=2+n*1.8f;
                        box(126-w+(n*7%11)-5,63+n*4,w*2,1.8f,1,0xffeda998);
                    }
                    shape(0xff0f1b37,-25,50,38,47,80,74,100,95,-25,119);
                    box(45,30,7,29,1,0xff172447);
                    box(43,28,11,5,1,0xffffc282);
                    shape(0xff131b3b,41,28,49,22,56,28);
                    break;
                case "shatter":
                    sky(0xff201b36,0xff763254,0xffe88864);
                    for(int i=0;i<33;i++) {
                        float x=15+(i*73)%170,y=9+(i*31)%84,r=3+i%6;
                        shape(i%3==0?0xffe99b86:0x77ffd9c4,x-r,y,x+r,y-3,x,y+r);
                    }
                    shape(0xffffbe98,70,19,103,19,91,44,69,52);
                    shape(0xfffee7bd,108,17,133,21,132,58,97,44);
                    shape(0xffe97a72,67,60,92,49,111,83,69,80);
                    shape(0xfff4bbae,101,51,136,63,134,81,118,83);
                    sparkle(142,26,8,0xffffefd4);
                    break;
                case "aurora-pages":
                    sky(0xff080e2e,0xff1b2f63,0xff484082);
                    for (int i=0;i<78;i++) dot(i*83%260-30,i*23%77,i%8==0?1:.48f,0x99cbfcff);
                    for (int i=-40; i<=240; i+=2) {
                        float y=(float)(43+14*Math.sin(i*.039)+9*Math.sin(i*.064+.4));
                        int hue=android.graphics.Color.rgb(68+Math.max(i,0)/2,252-Math.max(i,0)/2,225);
                        for(int j=0;j<9;j++) box(i,y-3*j,2.2f,4,0,(hue&0xffffff)|((170-20*j)<<24));
                    }
                    shape(0xff151d42,-42,68,20,49,77,81,133,64,165,71,210,45,255,74,255,130,-42,130);
                    shape(0xff070e23,-45,72,51,86,112,77,160,84,220,61,261,79,261,130,-45,130);
                    sparkle(143,16,4,0xffeffff9);
                    break;
                case "cube-pages":
                    sky(0xff101d3b,0xff203456,0xff453f7a);
                    shape(0xffc6f8ff,56,26,100,10,144,26,100,43);
                    shape(0xff51a9ed,56,26,100,43,100,92,56,74);
                    shape(0xff7668e4,144,26,100,43,100,92,144,74);
                    for (int i=0;i<3;i++) for (int j=0;j<3;j++) {
                        dot(66+i*12,39+i*4.8f+j*13,3.4f,0xffdbfeff);
                        dot(134-i*12,39+i*4.8f+j*13,3.4f,0xfff3e5ff);
                    }
                    sparkle(149,23,5,0xffffecbd);
                    break;
                case "comet-pager":
                    sky(0xff132142,0xff334980,0xff6b649c);
                    for (int i=0;i<44;i++) dot(i*83%240-20,i*47%96, i%6==0 ? 1.1f : .58f,0x9dcbf7ff);
                    for (int x=52;x<=148;x+=24) dot(x,50,4.5f,0x91ebeefe);
                    shape(0x8874beff,55,57,103,42,102,56);
                    shape(0xff92faff,68,54,103,46,103,52);
                    dot(100,50,19,0x3d7eebff);
                    shape(0xfffff9d5,100,29,105,45,119,50,105,54,100,71,95,55,81,50,95,45);
                    dot(100,50,5,0xffffffff);
                    break;
                case "frequency":
                    sky(0xff0d2e30, 0xff20574e);
                    int[] widths = {128,105,81,77,58,36};
                    int[] colors = {0xffffaa71,0xffffd991,0xffa4e3b7,0xff7bdbc7,0xff62c5c5,0xff8db9ee};
                    for (int i=0; i<6; i++) {
                        dot(26, 16+13*i, 3.4f, colors[i]);
                        box(37, 12+13*i, 134, 8, 4, 0xff306058);
                        box(37, 12+13*i, widths[i], 8, 4, colors[i]);
                    }
                    break;
                case "native-camera":
                case "prism": sunset(); break;
                case "gravity": marbles(); break;
                case "gesture": orbit(); break;
                case "ledger": ledger(); break;
                case "audio": garden(); break;
                case "sidebar": sidebar(); break;
                case "dance": dance(); break;
                case "orbit": planet(); break;
                case "compass": compass(); break;
                case "float": bubbles(); break;
                case "studio": studio(); break;
                case "synth": synth(); break;
                case "fish": aquarium(); break;
                case "water": glass(); break;
                case "timer": clock(); break;
                case "walk": hike(); break;
                case "pick": dice(); break;
            }
        }

        void tide() {
            sky(0xff122749, 0xff46749c, 0xffe0af9a, 0xffd9816a);
            for (int i = 0; i < 48; i++) dot(i*179%330-75, i*71%42, i%8==0 ? .8f : .4f, 0xbee8f3ff);
            dot(145, 43, 29, 0x25fff0ac);
            dot(145, 43, 23, 0x42fff0ac);
            dot(145, 43, 17, 0xffffefc1);
            shape(0xff374866, -160,52, 15,43, 23,49, 40,43, 70,57, 125,62, 167,53, 186,42, 360,44, 360,85, -160,85);
            for (int i=0; i<4; i++) {
                float y=60+11*i;
                path.rewind();
                path.moveTo(-160,110);
                for (int j=-160; j<=360; j+=4)
                    path.lineTo(j,y+(float)Math.sin(j*.066+i*2)*3);
                path.lineTo(360,110);
                p.setColor(new int[]{0xff14899a,0xff0e6c89,0xff115376,0xff0b3655}[i]);
                c.drawPath(path,p);
            }
            for (int i=0; i<10; i++) box(137+i*11%12-6,61+i*3,21-i*1.6f,1,1,0xaaffdd9c);
            box(87,23,1.6f,45,1,0xff142842);
            shape(0xffff7655,88,23,101,26,88,30);
            shape(0xfffff7d5,85,31,85,61,60,61);
            shape(0xffffbb82,85,31,85,61,78,61);
            shape(0xffff835e,91,33,115,61,91,61);
            shape(0xffffefd1,91,33,100,61,91,61);
            shape(0xff11233d,54,66,121,63,110,75,67,77);
            shape(0xffff9458,54,66,121,63,117,66,58,69);
            dot(100,70,1.4f,0xffffda92);
            dot(106,70,1.4f,0xffffda92);
            sparkle(34,24,3,0xffd4ffff);
        }

        void compass() {
            sky(0xff071529, 0xff08505a, 0xff0e2137);
            for (int i=0; i<85; i++) dot(i*179%330-75, i*73%101, i%7==0 ? 1 : .5f, 0x99bcf9ef);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(.8f);
            for (int r : new int[]{23,36,44,48,68}) dot(100,50,r,0x77a0f9ef);
            p.setStyle(Paint.Style.FILL);
            c.save();
            for (int i=0; i<6; i++) {
                dot(100,14,7,0xff60e4d4);
                dot(100,14,6,0xff112e40);
                dot(100,14,2,i==0 ? 0xffffbd7e : 0xffa9faf2);
                c.rotate(60,100,50);
            }
            c.rotate(30,100,50);
            shape(0xffffba72,100,29,106,50,100,48,94,50);
            shape(0xff8ff3e8,100,71,106,50,100,52,94,50);
            c.restore();
            sparkle(32,29,4,0xffd4ffff);
            sparkle(159,61,5,0xffffd7a4);
        }

        void planet() {
            sky(0xff0c1435, 0xff334f91, 0xff171732);
            for (int i = 0; i < 100; i++) dot(i*179%330-75, i*73%101, i%7==0 ? .9f : .5f, 0xbfd0e7ff);
            sparkle(35,27,4,0xffecfaff);
            sparkle(149,72,3,0xfff3faff);
            c.save();
            c.rotate(-17, 100,50);
            p.setStyle(Paint.Style.STROKE);
            for (int i=0; i<9; i++) {
                p.setStrokeWidth(i==5 ? .5f : 1.6f);
                oval(100,50,59+2*i,13+i*.6f, i<5 ? 0xffffc693 : 0xffb4d7fa);
            }
            p.setStyle(Paint.Style.FILL);
            p.setShader(new RadialGradient(83,29,53,new int[]{0xffe6fbff,0xff75dcff,0xff5f8cea,0xff24285a,0xff0f1739},
                    null, Shader.TileMode.CLAMP));
            dot(100,50,36,0xffffffff);
            p.setShader(null);
            p.setStyle(Paint.Style.STROKE);
            for (int i=0; i<9; i++) {
                p.setColor(i<5 ? 0xffffc693 : 0xffb4d7fa);
                p.setStrokeWidth(i==5 ? .5f : 1.6f);
                c.drawArc(41-2*i,37-i*.6f,159+2*i,63+i*.6f,0,180,false,p);
            }
            p.setStyle(Paint.Style.FILL);
            c.restore();
            dot(161,22,5,0xffffaf82);
            dot(160,21,3,0xffffdeb2);
        }

        void bubbles() {
            sky(0xff46cfd1, 0xff087486, 0xff06223e);
            for (int i = 0; i < 8; i++)
                shape(0x1533fff2,20+i*19,0,24+i*19,0,83+i*21,110,60+i*22,110);
            for (int i=0; i<46; i++) dot(i*41%260-30, i*53%100, 1+i%3*.3f, 0x66abffff);
            int[] tints = {0xffacccff,0xff5affd4,0xffffcd99,0xffbb9bff};
            for (int i=0; i<4; i++) {
                int x=new int[]{43,93,149,131}[i], y=new int[]{59,40,60,19}[i], r=new int[]{19,27,21,10}[i];
                p.setShader(new RadialGradient(x,y,r,new int[]{0x111e8daa,0x66136c97,tints[i]},
                        new float[]{0,.76f,1},Shader.TileMode.CLAMP));
                dot(x,y,r,0xffffffff);
                p.setShader(null);
                dot(x-r*.45f,y-r*.68f,r*.115f,0xfaffffff);
                dot(x-r*.67f,y-r*.46f,r*.055f,0xeaffffff);
                if(i==3) continue;
                box(x-r*.48f,y-r*.48f,r*.96f,r*.96f,r*.28f,tints[i]);
                dot(x,y,r*.23f,0xff10506c);
                dot(x,y,r*.09f,0xffe3ffff);
            }
        }

        void studio() {
            sky(0xff171632,0xff292744,0xff10142d);
            int[] colors = {0xff7be5cf,0xffaea1ff,0xffffb77b,0xfff27fa7};
            for(int col=0;col<17;col++) box(21+10*col,12,1,76,0,col%4==0?0x38ffffff:0x10ffffff);
            for(int row=0;row<4;row++) {
                int ink=colors[row], y=15+row*19;
                dot(13,y+6,3,ink);
                box(20,y,161,13,3,0x13ffffff);
                for(int i=0;i<16;i++)
                    if((i*7+row*3)%(row+3)<2)box(22+10*i,y+2,8,9,2,ink);
            }
            box(97,10,1.5f,79,0,0xfff9f2ff);
            dot(98,10,3,0xfff9f2ff);
        }

        void synth() {
            sky(0xff173341, 0xff142130, 0xff213656);
            for (int i = 0; i < 80; i++) {
                float h = (float)(Math.sin(i*.154) * Math.cos(i*.21) * 17);
                box(i*3-20, 23-Math.abs(h), 1.8f, 2+2*Math.abs(h), 1, 0xff75e9c9);
            }
            box(24, 42, 152, 50, 6, 0xff0b1424);
            for (int i = 0; i < 9; i++) {
                int color = i == 3 ? 0xff91f8d4 : i == 7 ? 0xffeeb46e : 0xffeff9fa;
                box(29+i*16, 46, 14, 41, 3, color);
            }
            for (int i : new int[]{1,2,4,5,6,8}) box(23+i*16, 45, 10, 26, 2, 0xff1b293d);
        }

        void dance() {
            sky(0xff122444, 0xff12445c, 0xff151d37);
            for (int i = 0; i < 60; i++) dot(i*47%210, i*71%97, .7f, 0x6676fff0);
            for (int i = -10; i < 70; i++) {
                float x = i*4f, t = i*.3f, h = 3 + 12 * (float)Math.pow(Math.sin(t), 4);
                box(x, 70-h, 2, 2*h, 1, x < 100 ? 0x9970ffed : 0x99ffe092);
            }
            int[] colors = {0xff64e5c1,0xfffea379,0xffb1a3ff,0xfffbd47e};
            for (int n=0; n<4; n++) {
                c.save();
                c.translate(43+n*38, new int[]{45,28,40,31}[n]);
                c.rotate(new int[]{-15,10,-9,16}[n]);
                box(-15,-15,30,30,9,colors[n]);
                dot(0,0,8,0xff13243d);
                dot(0,0,3,colors[n]);
                c.restore();
            }
        }

        void sidebar() {
            sky(0xff111632, 0xff143c52, 0xff08645e);
            for (int n=0; n<40; n++) {
                float h = 4f + 16f * (1f + (float)Math.sin(n*.56f))*Math.abs((float)Math.cos(n*.65f));
                box(n*6f-20, 50-h, 3, 2*h, 1.5f, 0x7754ead1);
            }
            box(43, 29, 117, 42, 15, 0xff0e2335);
            for (int n=0; n<3; n++) {
                float x=55+n*34, y=n==1?24:38;
                box(x, y, 26, 26, 8, n==0?0xff5bedd0:n==1?0xffff857e:0xffe0bdff);
                dot(x+13, y+13, n==1?7:6, 0xff142333);
                dot(x+13, y+13, 2, 0xfffbf2df);
            }
        }

        void sky(int... colors) {
            p.setShader(new LinearGradient(0, 0, 0, 100, colors, null, Shader.TileMode.CLAMP));
            c.drawPaint(p);
            p.setShader(null);
        }

        void dot(float x, float y, float r, int color) {
            p.setColor(color);
            c.drawCircle(x, y, r, p);
        }

        void box(float x, float y, float w, float h, float r, int color) {
            p.setColor(color);
            c.drawRoundRect(x, y, x + w, y + h, r, r, p);
        }

        void oval(float x, float y, float rx, float ry, int color) {
            p.setColor(color);
            c.drawOval(x - rx, y - ry, x + rx, y + ry, p);
        }

        void shape(int color, float... xy) {
            path.rewind();
            path.moveTo(xy[0], xy[1]);
            for (int i = 2; i < xy.length; i += 2) path.lineTo(xy[i], xy[i + 1]);
            path.close();
            p.setColor(color);
            c.drawPath(path, p);
        }

        void sparkle(float x, float y, float r, int color) {
            float d = r * .24f;
            shape(color, x,y-r, x+d,y-d, x+r,y, x+d,y+d, x,y+r, x-d,y+d, x-r,y, x-d,y-d);
        }

        void sunset() {
            sky(0xff624bb4, 0xfff6859e, 0xffffc777, 0xfff06787, 0xff44318c);
            p.setAntiAlias(false);
            for (int i = 0; i < 21; i++) box((i * 31) % 202, (i * 17) % 31, 1, 1, 0, 0xccfff3cd);
            for (int i = -9; i < 10; i++) {
                int w = 2 * Math.round((float) Math.sqrt(99 - i*i));
                box(105-w, 41+i*2, w*2, i < 3 ? 2 : 1, 0, 0xffffeea1);
            }
            box(33, 26, 37, 2, 0, 0xffffb5ac);
            box(45, 24, 12, 2, 0, 0xffffb5ac);
            box(124, 33, 34, 2, 0, 0xffffc0a2);
            for (int x = -100; x < 300; x += 4) {
                int y = Math.round(23 + 4 * (float) Math.sin(x * .071) + 2 * (float) Math.sin(x * .15)) * 2;
                box(x, y, 4, 62-y, 0, 0xffac568c);
                int near = 2 * Math.round(29 + Math.min(0, 12 - Math.abs(x-100)*.22f)
                        + 2 * (float) Math.sin(x * .18));
                if (x < 84 || x > 125) box(x, near, 4, 66-near, 0, 0xff54367d);
            }
            for (int i = 0; i < 13; i++) {
                box(80 + i*13 % 31, 63+i*2, 25-i, 1, 0, 0xffffc08c);
                box(97 + i*5 % 13, 63+i*2, 11-i*.65f, 1, 0, 0xfffff4b6);
            }
            shape(0xff282354, -100,68, 41,68, 41,75, 66,75, 66,80, 48,80, 48,87,
                    80,87, 80,93, 99,93, 99,100, -100,100);
            shape(0xff282354, 300,70, 156,70, 156,76, 145,76, 145,82, 166,82,
                    166,88, 138,88, 138,94, 113,94, 113,100, 300,100);
            for (int x : new int[]{10, 21, 37, 48, 159, 174, 191}) {
                int top = 27 + x * 3 % 26;
                for (int y = top; y < 78; y += 2) {
                    int width = 2 + (y-top)/9 * 2 - (y-top)%10/4*2;
                    box(x-width, y, width*2, 2, 0, 0xff282354);
                }
            }
        }

        void ball(float x, float y, float r, int highlight, int mid, int shadow) {
            dot(x + 2, y + r*.22f, r, 0x30041849);
            p.setShader(new RadialGradient(x-r*.35f, y-r*.45f, r*1.5f,
                    new int[]{highlight, mid, shadow, mid}, new float[]{0, .45f, .88f, 1}, Shader.TileMode.CLAMP));
            dot(x, y, r, 0xffffffff);
            p.setShader(null);
            dot(x-r*.35f, y-r*.45f, .16f*r, 0xeeffffff);
            dot(x-r*.07f, y-r*.6f, .06f*r, 0xc0ffffff);
        }

        void marbles() {
            sky(0xff142264, 0xff315cbd, 0xff85daef);
            for (int i = -15; i < 16; i++) {
                shape(0x26ffffff, 100+i*9,51, 100+i*32,100, 101+i*32,100);
            }
            for (int i = 0; i < 6; i++) box(-100, 51+i*i*1.7f, 400, .6f, 0, 0x26ffffff);
            ball(32, 30, 11, 0xfffff2fa, 0xffce86ff, 0xff6e3fcd);
            ball(62, 66, 19, 0xfffffdc8, 0xffffc839, 0xffe86516);
            ball(152, 62, 23, 0xffe8fffc, 0xff19edcd, 0xff085ab3);
            ball(105, 38, 29, 0xfffff4e7, 0xffff6483, 0xffb60872);
            ball(174, 21, 7, 0xfffbffff, 0xff80d4ff, 0xff364bd4);
            ball(19, 94, 24, 0xfffbffff, 0xff80d4ff, 0xff364bd4);
            sparkle(60, 23, 6, 0xffffffff);
            sparkle(112, 81, 4, 0xffffffff);
        }

        void orbit() {
            sky(0xff100d39, 0xff302179, 0xff1b1c52);
            for (int i = 0; i < 75; i++) dot(i*53%273-35, i*27%100, .7f, 0x99dffcff);
            c.rotate(-21, 100, 50);
            for (int i = 0; i < 3; i++) {
                p.setStyle(Paint.Style.STROKE);
                p.setStrokeWidth(1.3f);
                oval(100, 48, 52+i*16, 13+i*9, i == 1 ? 0xffa691ff : 0x8b80d3ff);
                p.setStyle(Paint.Style.FILL);
            }
            dot(32, 48, 5, 0xffffaf85);
            dot(142, 75, 3, 0xff65e2fa);
            c.rotate(21, 100, 50);
            dot(99, 39, 22, 0x22cfa5ff);
            dot(99, 39, 14, 0x449cdaff);
            sparkle(99, 39, 16, 0xfffcffff);
            sparkle(57, 21, 6, 0xffffda9d);
            c.rotate(-24, 99, 49);
            box(93, 44, 12, 44, 6, 0xffffc8ac);
            box(93, 71, 45, 44, 11, 0xffffc8ac);
            for (int i = 0; i < 3; i++) box(105+11*i, 65+4*i, 10, 21, 5, 0xffffb796);
            c.rotate(-33, 100, 97);
            box(89, 71, 13, 37, 6, 0xffffc8ac);
        }

        void ledger() {
            sky(0xffdaf9e5, 0xff75d9bc);
            c.rotate(-10, 92, 50);
            box(52, 15, 81, 80, 8, 0x26207d68);
            box(52, 10, 81, 80, 8, 0xff217e72);
            box(58, 10, 75, 76, 7, 0xfffffdf0);
            for (int i = 0; i < 5; i++) box(48, 20+13*i, 17, 5, 2, 0xff44b49a);
            box(72, 23, 42, 5, 2, 0xff25866e);
            box(72, 34, 26, 3, 1, 0xff90d8b6);
            for (int i = 0; i < 4; i++) box(72+10*i, 63-5*i, 7, 11+5*i, 2, 0xff53cfac);
            c.rotate(10, 92, 50);
            dot(134, 60, 29, 0x22005d52);
            dot(134, 56, 29, 0xff147e80);
            p.setColor(0xffffb243);
            c.drawArc(105, 27, 163, 85, 5, 106, true, p);
            p.setColor(0xffff715d);
            c.drawArc(108, 24, 166, 82, 270, 90, true, p);
            dot(134, 56, 11, 0xfffffdf0);
            sparkle(35, 41, 7, 0xffffffff);
            sparkle(166, 21, 6, 0xffffffff);
        }

        void garden() {
            sky(0xff42378d, 0xff8b54bc, 0xffffa792);
            for (int i = -24; i <= 24; i++) {
                float h = 4 + 30 * (float) Math.abs(Math.cos(i*.78) * Math.cos(i*.21));
                box(98+i*6, 45-h, 4, h*2, 2, i%3 == 0 ? 0xffffeebd : 0xffffb3cb);
            }
            oval(61, 124, 185, 43, 0xff564290);
            oval(155, 123, 133, 43, 0xff33306a);
            for (int x : new int[]{24, 47, 65, 137, 155, 180}) {
                int y = 51 + x * 7 % 28;
                box(x-1, y, 2, 100-y, 1, 0xff71e4b6);
                oval(x+5, y+15, 6, 3, 0xff82efba);
                for (int j = 0; j < 5; j++) {
                    dot(x, y-5, 4, x%2 == 0 ? 0xfff981bc : 0xffffdc81);
                    c.rotate(72, x, y);
                }
                dot(x, y, 3, 0xfffef1c2);
            }
        }

        void aquarium() {
            sky(0xff8be9f1, 0xff1baaca, 0xff1764a0);
            for (int x = -10; x < 290; x += 51) {
                shape(0x22ffffff, x,0, x+26,0, x-30,87, x-45,87);
                dot(x+22, 24, 3, 0x66ffffff);
                dot(x+28, 12, 1.6f, 0xbbffffff);
            }
            oval(98, 126, 245, 37, 0xff80d5ce);
            for (int x : new int[]{18, 38, 54, 155, 178, 194}) {
                c.rotate(x%32-16, x, 93);
                oval(x, 93, 6, 20+x%23, x%3 == 0 ? 0xff177c8b : 0xff33cbaf);
                c.rotate(16-x%32, x, 93);
            }
            shape(0xffff8843, 79,52, 54,34, 58,52, 54,70);
            oval(102, 43, 18, 17, 0xffff9241);
            oval(105, 51, 33, 21, 0xffffb83d);
            oval(105, 57, 31, 15, 0xffffdd86);
            oval(97, 55, 11, 7, 0xffff8732);
            dot(122, 47, 5, 0xffffffff);
            dot(123, 47, 3, 0xff232958);
            dot(145, 42, 4, 0x90ffffff);
            dot(151, 32, 2, 0x90ffffff);
        }

        void glass() {
            sky(0xff85c5fb, 0xffd5ffff, 0xff87d9ee);
            oval(100, 91, 48, 5, 0x301568bf);
            shape(0xbeffffff, 65,17, 135,17, 126,87, 74,87);
            oval(100, 87, 26, 5, 0xddffffff);
            oval(100, 17, 35, 7, 0xfff5ffff);
            oval(100, 17, 31, 4, 0xffb3e7fc);
            shape(0xff298eed, 72,41, 128,41, 123,84, 77,84);
            oval(100, 84, 23, 4, 0xff298eed);
            oval(100, 41, 28, 6, 0xff57ddfa);
            dot(106, 55, 4, 0xafffffff);
            dot(98, 68, 2, 0xafffffff);
            dot(117, 62, 2, 0xafffffff);
            shape(0xbcffffff, 74,24, 80,24, 85,78, 80,76);
            sparkle(140, 22, 9, 0xffffffff);
            sparkle(48, 56, 5, 0xffffffff);
            sparkle(154, 65, 4, 0xffffffff);
        }

        void clock() {
            sky(0xffffe4b3, 0xffffa782);
            oval(100, 89, 49, 6, 0x30a3442b);
            box(94, 10, 12, 17, 1, 0xff60445b);
            box(88, 7, 24, 8, 3, 0xff835065);
            dot(100, 54, 37, 0xffd44545);
            dot(100, 51, 37, 0xfff8674f);
            dot(100, 51, 31, 0xfffff7dc);
            p.setColor(0xffffc981);
            c.drawArc(73, 24, 127, 78, -90, 128, true, p);
            for (int i = 0; i < 12; i++) {
                dot(100, 25, 1.5f, 0xff745068);
                c.rotate(30, 100, 51);
            }
            c.rotate(45, 100, 51);
            box(98, 31, 4, 23, 2, 0xff453959);
            dot(100, 51, 4, 0xff453959);
            c.rotate(-45, 100, 51);
            sparkle(45, 30, 7, 0xfffffae6);
            sparkle(152, 64, 5, 0xfffffae6);
        }

        void hike() {
            sky(0xfffc927e, 0xffffd68c, 0xffffae74);
            dot(124, 33, 27, 0x45fff0a9);
            dot(124, 33, 21, 0xfffff1bb);
            shape(0xffe7856c, -120,70, 19,27, 56,49, 78,38, 119,59, 165,28, 310,65, 310,100, -120,100);
            shape(0xffa66174, -120,60, 42,38, 88,69, 146,49, 180,39, 320,67, 320,100, -120,100);
            oval(18, 124, 144, 66, 0xff65456c);
            oval(198, 112, 128, 54, 0xff453961);
            shape(0xffffae77, 92,68, 126,72, 95,81, 132,100, 74,100, 80,81, 115,73);
            for (int x : new int[]{8, 21, 29, 46, 58, 153, 164, 182, 192}) {
                int y = 19 + Math.min(x, 200-x)*2/3;
                for (int i = 0; i < 3; i++) shape(0xff282e50, x,y+10*i, x-10-i*3,y+31+i*13, x+10+i*3,y+31+i*13);
            }
            // Hiker with a red pack and hiking pole.
            shape(0xff252644, 88,60, 97,60, 100,79, 96,79, 92,66, 86,79, 82,79);
            box(88, 46, 10, 18, 4, 0xff302942);
            dot(94, 41, 5, 0xff302942);
            box(90, 37, 11, 3, 1, 0xffff784b);
            box(82, 45, 10, 16, 3, 0xfff75b42);
            box(83, 52, 8, 3, 1, 0xffffb26c);
            box(96, 52, 10, 3, 1, 0xff302942);
            box(104, 48, 1.6f, 30, 1, 0xff302942);
            for (int x : new int[]{57, 70}) {
                int y = x == 57 ? 22 : 16;
                shape(0xff8f4d60, x-5,y, x,y+2, x+5,y, x,y+4);
            }
        }

        void dice() {
            sky(0xff7264db, 0xffc897fa);
            for (int i = 0; i < 17; i++) {
                sparkle(i*57%222-10, i*31%100, i%4+2, i%2 == 0 ? 0xffffcf76 : 0xfff7dafa);
            }
            c.rotate(-16, 78, 51);
            box(49, 28, 58, 57, 12, 0xffc7bafb);
            box(49, 22, 58, 57, 12, 0xfffffaff);
            for (int x : new int[]{65, 91}) for (int y : new int[]{38, 64}) dot(x, y, 5, 0xff6647bf);
            dot(78, 51, 5, 0xff6647bf);
            c.rotate(16, 78, 51);
            c.rotate(17, 133, 48);
            box(109, 30, 48, 48, 10, 0xffda3d6c);
            box(109, 24, 48, 48, 10, 0xffff677d);
            for (int i = -1; i <= 1; i++) dot(133+i*11, 48-i*11, 4.5f, 0xfffff6ea);
        }
    }
}
