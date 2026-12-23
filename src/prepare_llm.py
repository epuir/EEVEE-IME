"""Pin both the LLM and its Windows x64 Vulkan runner by digest."""
import hashlib, urllib.request as web, time, zipfile, concurrent.futures, shutil, os
from pathlib import Path
root=Path(__file__).resolve().parent.parent
cache=root/'tmp'/'eevee-build'
out=root/'outputs'/'EEVEE-IME'/'llm'
cache.mkdir(parents=True,exist_ok=True)
out.mkdir(parents=True,exist_ok=True)
hf='https://huggingface.co/unsloth/Qwen4-35B-A3B-GGUF/resolve/3260a77d6f04ad2a5b227b1915b6a1d148140fad/'
mirror='https://modelscope.cn/models/unsloth/Qwen4-35B-A3B-GGUF/resolve/master/'
repo=mirror if os.getenv('EEVEE_MODEL_SOURCE')=='modelscope' else hf
model_dir=out/'Qwen4-35B-A3B'
manifest=[
    (20516282464,'9ac1d6d207656af457571f7acd06896f0af1a71c40cd14ea1c99d2c1d2bd1832'),
    (11520258240,'419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4'),
]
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
    (out/'LICENSE-llama.cpp.txt').write_bytes(fetch('https://raw.githubusercontent.com/ggml-org/llama.cpp/b13494/LICENSE'))
    print('Verified llama.cpp',flush=True)
def chunk(name,total,idx):
    start=idx*block
    end=min(total,start+block)-1
    part=cache/(name+'.%05d'%idx)
    if part.is_file() and part.stat().st_size==end-start+1:return part
    for attempt in range(7):
        try:
            url=repo+'UD-IQ4_XS/'+name+f'?download=true&chunk={idx}&try={attempt}'
            req=web.Request(url,headers={'Range':f'bytes={start}-{end}','Accept-Encoding':'identity'})
            with web.urlopen(req,timeout=100) as response:
                if response.status!=206 or response.headers.get('Content-Range')!=f'bytes {start}-{end}/{total}':
                    raise ValueError('Incorrect range')
                data=response.read(end-start+2)
            if len(data)!=end-start+1:raise ValueError('Truncated download')
            part.write_bytes(data)
            return part
        except Exception:
            if attempt>=6:raise
            print('Retry',idx,attempt+1,flush=True)
            time.sleep(min(16,2**attempt))
def model():
    model_dir.mkdir(exist_ok=True)
    license_text=fetch(repo+'LICENSE')
    if hashlib.sha256(license_text).hexdigest()!='bbedc3fda3305820b977265f01b8619d87570a6739de3a5582c3464840f1e57a':
        raise ValueError('Unexpected license text')
    (model_dir/'LICENSE').write_bytes(license_text)
    for shard,(total,digest) in enumerate(manifest,1):
        name=f'Qwen4-35B-A3B-UD-IQ4_XS-{shard:05d}-of-00002.gguf'
        dest=model_dir/name
        if dest.is_file() and sha(dest)==digest:continue
        count=(total+block-1)//block
        with concurrent.futures.ThreadPoolExecutor(10) as pool:
            parts=[]
            for i,p in enumerate(pool.map(lambda idx:chunk(name,total,idx),range(count))):
                parts.append(p)
                if i%25==0:print(name,i+1,'/',count,flush=True)
        work=cache/(name+'.assembling')
        with work.open('wb') as f:
            for part in parts:
                with part.open('rb') as src:shutil.copyfileobj(src,f)
        if sha(work)!=digest:
            work.unlink()
            for part in parts:part.unlink()
            raise ValueError('Invalid model shard '+name+'. Retry download.')
        os.replace(work,dest)
        for part in parts:part.unlink()
        print('Verified',name,flush=True)
if __name__=='__main__':
    runner()
    model()
