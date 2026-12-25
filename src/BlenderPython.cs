using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static class BlenderPython {
    // Resolve the interpreter belonging to the target window. Do not run a
    // Python from PATH, a project directory, or a different Blender version.
    internal static string Find(uint pid){
      if(pid==0||pid>int.MaxValue)return null;
      try{
        using(var host=Process.GetProcessById((int)pid)){
          var exe=host.MainModule.FileName;
          if(!string.Equals(Path.GetFileName(exe),"blender.exe",StringComparison.OrdinalIgnoreCase))return null;
          var info=FileVersionInfo.GetVersionInfo(exe);
          if(info.FileMajorPart<2||!string.Equals(info.ProductName,"Blender",StringComparison.OrdinalIgnoreCase))return null;
          var version=info.FileMajorPart+"."+info.FileMinorPart;
          var python=Path.Combine(Path.GetDirectoryName(exe),version,"python","bin","python.exe");
          return File.Exists(python)&&!host.HasExited?python:null;
        }
      }catch{return null;}
    }

    // The command line is constant. Source is data on stdin and is never
    // evaluated. compile also catches errors ast.parse accepts, e.g. a
    // module-level return. The AST test is a completeness heuristic, not
    // runtime validation of Blender's API or a security sandbox for scripts.
    const string Checker=@"
import ast, re, sys

def stop(kind, line=0, column=0, detail=''):
    detail = ' '.join(detail.split())[:140].encode('ascii', 'replace').decode()
    print(kind, max(0, line or 0), max(0, column or 0), detail, sep='\t')
    sys.exit(0)

source = sys.stdin.buffer.read().decode('utf-8-sig')
try:
    compile(source, '<Blender>', 'exec', dont_inherit=True)
    tree = ast.parse(source)
except SyntaxError as error:
    kind = 'indent' if isinstance(error, IndentationError) else 'syntax'
    stop(kind, error.lineno, error.offset, error.msg)
except (RecursionError, MemoryError, ValueError, OverflowError):
    stop('complex')

aliases, functions = {}, {}
for node in tree.body:
    if isinstance(node, ast.Pass):
        stop('stub', node.lineno)
for node in ast.walk(tree):
    if isinstance(node, (ast.Import, ast.ImportFrom)):
        for name in node.names:
            module = node.module if isinstance(node, ast.ImportFrom) else ''
            full = (module + '.' if module else '') + name.name
            if full == 'bpy.*':
                aliases.update(ops='bpy.ops', data='bpy.data')
            elif full.split('.')[0] in ('bpy', 'bmesh'):
                aliases[name.asname or name.name.split('.')[0]] = full if name.asname or module else full.split('.')[0]
    if isinstance(node, ast.FunctionDef):
        functions[node.name] = node
        if len(node.body) == 1 and isinstance(node.body[0], ast.Pass):
            stop('stub', node.lineno)
    if (isinstance(node, ast.Constant) and node.value is Ellipsis or
        isinstance(node, ast.Name) and node.id == 'NotImplementedError' or
        isinstance(node, ast.Expr) and isinstance(node.value, ast.Name)):
        stop('stub', node.lineno)
if not aliases:
    stop('import')
for line, text in enumerate(source.splitlines(), 1):
    if re.match(r'^\s*#\s*(?:\.{3}|…|TODO\b|FIXME\b|此处省略|其余代码省略|其余代码同上)', text, re.I):
        stop('stub', line)

def path(expr):
    attrs = []
    while isinstance(expr, ast.Attribute):
        attrs.append(expr.attr)
        expr = expr.value
    if isinstance(expr, ast.Name):
        attrs.append(aliases.get(expr.id, expr.id))
    return '.'.join(reversed(attrs))

# Enter functions called by the module, not an uncalled example definition.
pending = [tree]
while pending:
    node = pending.pop()
    if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.Lambda)):
        continue
    if isinstance(node, ast.Call):
        name = path(node.func)
        called = functions.pop(name.rsplit('.', 1)[-1], None)
        if called is not None:
            pending.extend(called.body)
        if (name.startswith(('bpy.ops.mesh.', 'bpy.ops.curve.', 'bpy.ops.surface.',
                             'bpy.ops.transform.', 'bpy.ops.sculpt.', 'bpy.ops.font.',
                             'bpy.ops.armature.', 'bpy.ops.geometry.', 'bmesh.ops.')) or
            name.startswith('bpy.ops.object.') and name.endswith(('add', 'apply', 'join', 'convert', 'duplicate', 'smooth', 'flat')) or
            name.startswith('bpy.data.') and name.endswith('.new') or
            name.endswith(('.from_pydata', '.to_mesh', '.objects.link', '.modifiers.new',
                           '.materials.append', '.verts.new', '.faces.new', '.keyframe_insert'))):
            stop('ok')
    if isinstance(node, ast.Attribute) and isinstance(node.ctx, ast.Store) and node.attr in (
            'location', 'rotation_euler', 'rotation_quaternion', 'scale', 'dimensions', 'co',
            'matrix_world', 'active_material', 'diffuse_color', 'default_value', 'body'):
        stop('ok')
    pending.extend(ast.iter_child_nodes(node))
stop('model')
";

    const string Missing="未找到当前 Blender 自带的 Python，无法校验，未自动上屏";
    const string Failed="Blender Python 校验失败，未自动上屏";
    internal static Task<string> Check(string python,string source,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(string.IsNullOrWhiteSpace(source))return Task.FromResult("未生成 Blender Python 脚本");
      if(source.Length>Writing.Limit)return Task.FromResult("Blender 脚本超过 "+Writing.Limit+" 个字符，请缩短后再上屏");
      if(!File.Exists(python))return Task.FromResult(Missing);
      return Task.Run(()=>Run(python,source,ct),ct);
    }

    static string Run(string python,string source,CancellationToken ct){
      var start=new ProcessStartInfo(python,"-I -S -B -c \""+Checker+"\""){
        WorkingDirectory=Path.GetDirectoryName(python),UseShellExecute=false,CreateNoWindow=true,
        RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
      };
      using(var child=new Process{StartInfo=start})
      using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
        string output=null;
        try{
          var bytes=new UTF8Encoding(false,true).GetBytes(source);
          ct.ThrowIfCancellationRequested();
          child.Start();
          timeout.CancelAfter(5000);
          using(timeout.Token.Register(()=>{try{if(!child.HasExited)child.Kill();}catch{}})){
            // Drain warnings concurrently so a full stderr pipe cannot stall stdin.
            child.BeginErrorReadLine();
            using(var input=child.StandardInput.BaseStream)input.Write(bytes,0,bytes.Length);
            output=child.StandardOutput.ReadToEnd();
            child.WaitForExit();
            if(child.ExitCode!=0)output=null;
          }
        }catch(Exception){output=null;}
        finally{try{if(!child.HasExited)child.Kill();}catch{}}
        ct.ThrowIfCancellationRequested();
        if(timeout.IsCancellationRequested)return "Blender Python 校验超时，未自动上屏";
        var parts=(output??"").TrimEnd('\r','\n').Split('\t');
        if(parts.Length!=4)return Failed;
        var location=(parts[1]=="0"?"":"第 "+parts[1]+" 行")+(parts[2]=="0"?"":"第 "+parts[2]+" 列");
        switch(parts[0]){
          case "ok":return null;
          case "indent":return "Python 缩进错误 "+location+" "+parts[3];
          case "syntax":return "Python 语法错误 "+location+" "+parts[3];
          case "complex":return "Python 代码过于复杂，请拆分过长的表达式";
          case "stub":return "Python "+location+" 存在占位符或未完成的代码，请补全";
          case "import":return "缺少 bpy 或 bmesh 导入，请返回完整 Blender Python 脚本";
          case "model":return "未找到实际建模操作，请补全建模代码并调用入口函数";
          default:return Failed;
        }
      }
    }
  }
}
