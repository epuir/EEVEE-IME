#if CHECK
using System;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static Task CheckBlenderInsert(){
      var frame=(IntPtr)21;
      var other=(IntPtr)22;
      var target=new Native.Target{Window=frame,Focus=frame,App="BLENDER.EXE",Process=456,Field=FieldKind.Text};
      Assert(BlenderInsert.Source(target,456,"blender.exe")&&!BlenderInsert.Source(target,123,"blender.exe")&&
        !BlenderInsert.Source(target,456,"notepad.exe")&&!BlenderInsert.Source(null,456,"blender.exe"),
        "Blender paste: original process and actual executable required");
      target.Field=FieldKind.Protected;
      Assert(!BlenderInsert.Source(target,456,"blender.exe"),"Blender paste: protected field refused");
      target.Field=FieldKind.Text;
      target.Focus=other;
      Assert(!BlenderInsert.Source(target,456,"blender.exe"),"Blender paste: native child control refused");
      target.Focus=frame;
      Assert(BlenderInsert.Ready(target,frame,frame,true,false)&&
        !BlenderInsert.Ready(target,other,frame,true,false)&&!BlenderInsert.Ready(target,frame,other,true,false)&&
        !BlenderInsert.Ready(target,frame,frame,false,false)&&!BlenderInsert.Ready(target,frame,frame,true,true),
        "Blender paste: reject changed foreground, pointer, focus and held modifiers");
      var startPoint=new System.Drawing.Point(-262,88);
      Assert(!BlenderInsert.Moved(startPoint,startPoint)&&
        !BlenderInsert.Moved(startPoint,new System.Drawing.Point(-261,90))&&
        BlenderInsert.Moved(startPoint,new System.Drawing.Point(388,88)),
        "Blender paste: require deliberate pointer motion, including across displays");
      const string start="import bpy\r\nif True:\r\n\tprint('测试')\n#";
      string longScript=start+new string('x',Writing.Limit-start.Length);
      Assert(BlenderInsert.Valid(longScript)&&!BlenderInsert.Valid(longScript+"x")&&
        !BlenderInsert.Valid("import bpy\0")&&!BlenderInsert.Valid(null)&&!BlenderInsert.Valid(" \r\n"),
        "Blender paste: long indented Unicode script accepted intact within the full writing budget");
      var bytes=BlenderInsert.Payload(longScript);
      Assert(bytes.Length==(longScript.Length+1)*2&&System.Text.Encoding.Unicode.GetString(bytes)==longScript+"\0",
        "Blender paste: CF_UNICODETEXT retains all Chinese text, line endings and indentation with a NUL terminator");
      Assert(BlenderInsert.Unchanged(123,123,frame,frame)&&!BlenderInsert.Unchanged(123,124,frame,frame)&&
        !BlenderInsert.Unchanged(123,123,frame,other)&&!BlenderInsert.Unchanged(0,0,frame,frame),
        "Blender paste: never restore over a newer clipboard, a new owner or an invalid sequence");
      return Task.CompletedTask;
    }
  }
}
#endif
