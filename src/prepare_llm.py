"""Pin both the LLM and its Windows x64 Vulkan runner by digest."""
import hashlib, urllib.request as web, time, zipfile, concurrent.futures, shutil, os
from pathlib import Path
root=Path(__file__).resolve().parent.parent
cache=root/'tmp'/'eevee-build'
out=root/'outputs'/'EEVEE-IME'/'llm'
cache.mkdir(parents=True,exist_ok=True)
out.mkdir(parents=True,exist_ok=True)
hf='https://huggingface.co/Qwen/Qwen3-8B-GGUF/resolve/7c41481f57cb95916b40956ab2f0b139b296d974/'
gguf='Qwen3-8B-Q4_K_M.gguf'
digest='d98cdcbd03e17ce47681435b5150e34c1417f50b5c0019dd560e4882c5745785'
total=5027783488
block=16*1024**2
def sha(path):
    with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def fetch(url,headers={}):
    with web.urlopen(web.Request(url,headers=headers),timeout=85) as f:return f.read()
def runner():
    pkg=cache/'llama-b13494-bin-win-vulkan-x64.zip'
    checksum='8f818781ad7e71cd4456761a57a8dde9b070dc4ec925d8aa76fc5ba84985452f'
    if not pkg.exists() or sha(pkg)!=checksum:
        pkg.write_bytes(fetch('https://github.com/ggml-org/llama.cpp/releases/download/b13494/'+pkg.name))
    if sha(pkg)!=checksum:raise ValueError('Invalid runner')
    with zipfile.ZipFile(pkg) as z:
        for name in z.namelist():
            short=Path(name).name
            if short.lower().endswith('.dll') or short.lower()=='llama-server.exe' or 'license' in short.lower():
                if not z.getinfo(name).is_dir():(out/short).write_bytes(z.read(name))
    (out/'LICENSE-Qwen.txt').write_bytes(fetch(hf+'LICENSE'))
    (out/'LICENSE-llama.cpp.txt').write_bytes(fetch('https://raw.githubusercontent.com/ggml-org/llama.cpp/b13494/LICENSE'))
    print('Verified llama.cpp',flush=True)
def chunk(i):
    start=i*block; end=min(total,start+block)-1
    part=cache/('qwen8b.%04d'%i)
    if part.exists() and part.stat().st_size==end-start+1:return part
    for attempt in range(6):
        try:
            req=web.Request(hf+gguf+f'?download=true&chunk={i}&try={attempt}',headers={'Range':f'bytes={start}-{end}'})
            with web.urlopen(req,timeout=100) as f:
                if f.status!=206 or f.headers.get('Content-Range')!=f'bytes {start}-{end}/{total}':raise ValueError(f.headers.get('Content-Range'))
                data=f.read(end-start+2)
            if len(data)!=end-start+1:raise ValueError('truncated')
            part.write_bytes(data)
            return part
        except Exception as e:
            if attempt>=5:raise
            print('retry',i,attempt,str(e)[:75],flush=True);time.sleep(1+attempt*2)
def model():
    if (out/gguf).exists() and sha(out/gguf)==digest:return
    count=(total+block-1)//block
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        parts=[]
        for i,p in enumerate(pool.map(chunk,range(count))):
            parts.append(p)
            if i%15==0:print(i+1,'/',count,flush=True)
    work=cache/'qwen assembling.gguf'
    with work.open('wb') as f:
        for path in parts:
            with path.open('rb') as src:shutil.copyfileobj(src,f)
    if sha(work)!=digest:raise ValueError('Invalid model')
    os.replace(work,out/gguf)
    for path in parts:path.unlink()
    print('Qwen verified',flush=True)
with concurrent.futures.ThreadPoolExecutor(2) as ex:
    first=ex.submit(runner);other=ex.submit(model);first.result();other.result()
