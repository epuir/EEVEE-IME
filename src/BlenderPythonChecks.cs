#if CHECK
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckBlenderPython(){
      var ct=CancellationToken.None;
      const string cube="import bpy\nbpy.ops.mesh.primitive_cube_add(size=2)\n";
      using(var self=Process.GetCurrentProcess())
        Assert(BlenderPython.Find((uint)self.Id)==null,"Blender: reject unrelated process");
      Assert((await BlenderPython.Check(null,cube,ct)).Contains("未找到"),"Blender: missing Python blocks insertion");
      Assert((await BlenderPython.Check(null,new string('x',Writing.Limit+1),ct)).Contains("超过"),
        "Blender: never truncate Python to fit");
      bool cancelled=false;
      try{await BlenderPython.Check(null,cube,new CancellationToken(true));}
      catch(OperationCanceledException){cancelled=true;}
      Assert(cancelled,"Blender: propagate cancellation");
      string python=null;
      foreach(var host in Process.GetProcessesByName("blender"))
        using(host)python=python??BlenderPython.Find((uint)host.Id);
      if(python==null){
        Console.WriteLine("SKIP Blender: no running host with bundled Python");
        return;
      }
      // Neither bpy nor bmesh is importable in this standalone interpreter.
      // A successful check therefore also verifies that it does not run the script.
      var script="# "+new string('长',50000)+"\r\nimport bpy as b\r\ndef 创建():\r\n"+
        "    b.ops.mesh.primitive_uv_sphere_add(radius=1)\r\nif __name__ == '__main__':\r\n    创建()\r\n";
      Assert(await BlenderPython.Check(python,script,ct)==null,"Blender: complete long UTF-8 script with invoked entry point");
      Assert(await BlenderPython.Check(python,"import bmesh\nbm=bmesh.new()\nbmesh.ops.create_cube(bm,size=1)",ct)==null,
        "Blender: bmesh construction");
      Assert(await BlenderPython.Check(python,"from bpy import ops as op\nop.mesh.primitive_cube_add()",ct)==null,
        "Blender: bpy import alias");
      var problem=await BlenderPython.Check(python,"import bpy\nbpy.ops.mesh.primitive_cube_add(",ct);
      Assert(problem!=null&&problem.Contains("第 2 行")&&problem.Contains("列"),"Blender: syntax location");
      problem=await BlenderPython.Check(python,"import bpy\ndef make():\nbpy.ops.mesh.primitive_cube_add()",ct);
      Assert(problem!=null&&problem.Contains("缩进")&&problem.Contains("第 3 行"),"Blender: indentation diagnosis");
      Assert((await BlenderPython.Check(python,cube+"return\n",ct)).Contains("第 3 行"),
        "Blender: catch compilation errors beyond AST parsing");
      Assert((await BlenderPython.Check(python,"# 在文本编辑器中按 Alt + P 运行\n# 自动生成模型",ct)).Contains("缺少"),
        "Blender: reject explanation only");
      Assert((await BlenderPython.Check(python,"import bpy\nprint('bpy.ops.mesh.primitive_cube_add()')",ct)).Contains("建模"),
        "Blender: strings do not count as modeling");
      Assert((await BlenderPython.Check(python,"import bpy\ndef make():\n    bpy.ops.mesh.primitive_cube_add()",ct)).Contains("入口"),
        "Blender: reject an uncalled example");
      Assert((await BlenderPython.Check(python,cube+"...\n",ct)).Contains("第 3 行"),
        "Blender: reject partial code");
      Assert((await BlenderPython.Check(python,cube+"# 此处省略其余步骤\n",ct)).Contains("第 3 行"),
        "Blender: reject omitted steps");
    }
  }
}
#endif
