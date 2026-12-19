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
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        dll='Microsoft.ML.OnnxRuntime.dll' if pkg=='microsoft.ml.onnxruntime.managed' else name+'.dll'
        paths=[p for p in z.namelist() if p.endswith('/'+dll) and p.startswith('lib/')]
        pick=next(p for tfm in ['net461','net46','netstandard2.0'] for p in paths if '/'+tfm+'/' in p)
        (runtime/dll).write_bytes(z.read(pick))
        for f in z.namelist():
            if 'license' in f.lower() or 'thirdpartynotices' in f.lower(): (notices/(name+'-'+Path(f).name)).write_bytes(z.read(f))
with concurrent.futures.ThreadPoolExecutor(5) as pool:
    list(pool.map(get_package,[('Microsoft.ML.OnnxRuntime.Managed','1.24.4'),('System.Memory','4.5.5'),('System.Buffers','4.5.1'),('System.Numerics.Vectors','4.5.0'),('System.Runtime.CompilerServices.Unsafe','4.5.3')]))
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
