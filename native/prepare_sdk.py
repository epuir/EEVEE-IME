"""Fetch official pinned Windows SDK component packages into the local build cache."""
from pathlib import Path
import concurrent.futures,urllib.request,zipfile,hashlib,shutil,sys
metadata_only='--metadata' in sys.argv
out=Path(__file__).resolve().parents[1]/'tmp'/'sdk'
out.mkdir(parents=True,exist_ok=True)
def fetch(pair):
    suffix,digest=pair
    if metadata_only and suffix:return
    name='microsoft.windows.sdk.cpp'+suffix
    p=out/(name+'.nupkg')
    url=f'https://api.nuget.org/v3-flatcontainer/{name}/10.0.26100.9457/{name}.10.0.26100.9457.nupkg'
    if not p.exists():
        with urllib.request.urlopen(url,timeout=120) as src,p.open('wb') as f:shutil.copyfileobj(src,f)
    with p.open('rb') as f:
        if hashlib.file_digest(f,'sha256').hexdigest()!=digest:raise ValueError('Invalid SDK file: '+str(p))
    with zipfile.ZipFile(p) as z:
        for file in z.namelist():
            if file=='c/UnionMetadata/10.0.26100.0/Windows.winmd':z.extract(file,out)
            elif not metadata_only and ('/include/' in file.lower() or file.lower().endswith(('.lib','/rc.exe','/rcdll.dll'))):z.extract(file,out)
with concurrent.futures.ThreadPoolExecutor(3) as pool:
    list(pool.map(fetch,{'':'1c8b332abba402808880ddba4d70e663f834ded44cf4771a2c191e9485e7cdcd','.x64':'52bd17c63d3b6d268f385c358f34d0eb595b9c1deb3273855abd2ec5c095d132','.x86':'cad387a065b165a3897857c24fb314f1a051092e3fdcbafe32dae02642e90688'}.items()))
