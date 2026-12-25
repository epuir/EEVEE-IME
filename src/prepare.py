"""Prepare portable x64 data and runtime. Run from this directory, Python 3.11+."""
import io, hashlib, json, pathlib, shutil, sys, zipfile, subprocess, urllib.request, concurrent.futures
from pathlib import Path
root=Path(__file__).resolve().parent
cache=root.parent/'tmp'/'eevee-build'
dest=root.parent/'outputs'/'EEVEE-IME'
runtime=dest/'runtime'
data=dest/'model'
notices=dest/'licenses'
for d in (cache,runtime,data,notices):d.mkdir(parents=True,exist_ok=True)
if not (cache/'packages'/'onnxruntime'/'capi'/'onnxruntime.dll').exists() or not (cache/'packages'/'pypinyin').exists():
    subprocess.check_call([sys.executable,'-m','pip','install','--no-deps','--target',str(cache/'packages'),'pypinyin==0.55.0','onnxruntime==1.24.4'])
sys.path.insert(0,str(cache/'packages'))
from pypinyin import pinyin,Style
def download(url,path):
    if not path.is_file():
        with urllib.request.urlopen(url,timeout=75) as response: contents=response.read()
        path.write_bytes(contents)
    return path.read_bytes()
def get_package(pair):
    name,ver=pair
    pkg=name.lower()
    raw=download('https://api.nuget.org/v3-flatcontainer/'+pkg+'/'+ver+'/'+pkg+'.'+ver+'.nupkg',cache/(pkg+'.'+ver+'.nupkg'))
    if pkg=='esprima':
        if hashlib.sha256(raw).hexdigest()!='5e4e4957bd4d2ea88ad66fcce3c7dd98b6035f1f39bcee87c890b9cf60b069a4':raise ValueError('Esprima checksum mismatch')
        license_text=download('https://raw.githubusercontent.com/sebastienros/esprima-dotnet/4661614f09d4bb476a552f8dae82a5887060d570/LICENSE.txt',cache/'esprima.3.0.5.license')
        if hashlib.sha256(license_text).hexdigest()!='c8642f25f131685102609e99b92da47d51c2ad4ecadccb6d96e6d906c2f357d6':raise ValueError('Esprima license checksum mismatch')
        (notices/'Esprima-LICENSE.txt').write_bytes(license_text)
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        if pkg=='microsoft.web.webview2':
            if hashlib.sha256(raw).hexdigest()!='ce932a5fc2e49a050839434eec3d31f8ff0b7cb8e2ffcc79cb541b256f4b1f2b':raise ValueError('WebView2 checksum mismatch')
            for dll in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll'):
                (runtime/dll).write_bytes(z.read('lib/net462/'+dll))
            (runtime/'WebView2Loader.dll').write_bytes(z.read('runtimes/win-x64/native/WebView2Loader.dll'))
            for f in ('LICENSE.txt','NOTICE.txt'):(notices/('WebView2-'+f)).write_bytes(z.read(f))
            return
        dll={'microsoft.ml.onnxruntime.managed':'Microsoft.ML.OnnxRuntime.dll',
             'microsoft.codeanalysis.common':'Microsoft.CodeAnalysis.dll'}.get(pkg,name+'.dll')
        paths=[p for p in z.namelist() if p.endswith('/'+dll) and p.startswith('lib/')]
        pick=next(p for tfm in ['net462','net461','net46','netstandard2.0'] for p in paths if '/'+tfm+'/' in p)
        (runtime/dll).write_bytes(z.read(pick))
        for f in z.namelist():
            if 'license' in f.lower() or 'thirdpartynotices' in f.lower(): (notices/(name+'-'+Path(f).name)).write_bytes(z.read(f))
with concurrent.futures.ThreadPoolExecutor(5) as pool:
    list(pool.map(get_package,[('Microsoft.ML.OnnxRuntime.Managed','1.24.4'),('System.Memory','4.5.5'),('System.Buffers','4.5.1'),('System.Numerics.Vectors','4.5.0'),('System.Runtime.CompilerServices.Unsafe','6.0.0'),
        ('Microsoft.Web.WebView2','1.0.4402.50'),('Esprima','3.0.5'),('Microsoft.CodeAnalysis.Common','4.8.0'),('Microsoft.CodeAnalysis.CSharp','4.8.0'),
        ('System.Collections.Immutable','7.0.0'),('System.Reflection.Metadata','7.0.0'),
        ('System.Text.Encoding.CodePages','7.0.0'),('System.Threading.Tasks.Extensions','4.5.4')]))
# Both Roslyn NuGet packages specify the MIT expression and copyright in their
# nuspec. Include its text alongside their original third-party notices.
mit=(notices/'System.Memory-LICENSE.TXT').read_text(encoding='utf-8-sig')
(notices/'Roslyn-LICENSE.txt').write_text(mit.replace('Copyright (c) .NET Foundation and Contributors',
    'Copyright (c) Microsoft Corporation.'),encoding='utf-8')
ort=cache/'packages'/'onnxruntime'
for name in ['onnxruntime.dll','onnxruntime_providers_shared.dll']:
    shutil.copyfile(ort/'capi'/name,runtime/name)
for name in ['LICENSE','ThirdPartyNotices.txt']:
    shutil.copyfile(ort/name,notices/('ORT-'+name))
shutil.copyfile(cache/'packages'/'pypinyin-0.55.0.dist-info'/'licenses'/'LICENSE.txt',notices/'pypinyin-license.txt')
for name,digest in {'lm_step.ort':'827d9ecae4fdfb8ac06d15fbcef827705a55f72ea5e39c96f805f2f1350ee58f','vocab.json':'d7fb2e70de9f0c2c65b822a8fbf604655bfef6d0dcd8f1975d73f1cd5ea7f038','model.json':'fdeb4f150fd6a9f937b130ccef4f3248436a9b783202e125fd0a2d1fe3661283','LICENSE':'','NOTICE':''}.items():
    contents=download('https://huggingface.co/msime/pinyin-ime-keystroke-reranker-25M/resolve/main/'+name,cache/name)
    if digest and hashlib.sha256(contents).hexdigest()!=digest:raise ValueError('Model validation failed '+name)
    (data/name).write_bytes(contents)
tokens=json.loads((data/'vocab.json').read_text('utf-8'))['tokens']
# Pinyin variants that occur often in conversation.
extra=dict(行='hang xing',长='zhang chang',得='de dei',了='le liao',地='di de',还='hai huan',重='chong zhong',着='zhe zhao zhuo',只='zhi',乐='le yue',说='shuo',差='cha chai',角='jiao jue',为='wei',传='chuan zhuan',吗='ma',便='bian pian',都='dou du',将='jiang',要='yao',没='mei mo',见='jian xian',的='de di',谁='shei shui',玩='wan',弹='tan dan',好='hao',处='chu',给='gei ji',和='he huo',单='dan shan',数='shu',觉='jue jiao',系='xi ji',会='hui kuai',应='ying',藏='cang zang',落='luo la',种='zhong',调='diao tiao',更='geng',占='zhan',量='liang',嗯='en',哪='na nei',血='xue xie',强='qiang jiang',了不起='liao',转='zhuan',发='fa',供='gong',干='gan',薄='bao bo',解='jie xie',价='jia',参='can shen',朝='chao zhao',省='sheng xing',睡='shui',结='jie',降='jiang xiang')
with (data/'keys.tsv').open('w',encoding='utf-8',newline='\n') as f:
    for i,ch in enumerate(tokens):
        if len(ch)!=1:continue
        codes=''
        if '\u4e00'<=ch<='\u9fff':
            codes=extra.get(ch) or pinyin(ch,style=Style.NORMAL,strict=False)[0][0]
            if not codes.isascii():codes=''
        f.write(f'{i}\t{ord(ch)}\t{codes}\n')
print('Resources prepared:',dest)
