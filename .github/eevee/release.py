"""Release tested binaries from the trusted main branch. Never execute downloaded files."""
import base64
import hashlib
import http.client
import json
import os
from pathlib import Path
import plistlib
import re
import shutil
import struct
import sys
import tempfile
import time
import urllib.request
import zipfile

REPO = 'epuir/EEVEE-IME'
URL = 'https://github.com/' + REPO
NUMBER = r'(?:0|[1-9][0-9]{0,7})'
VERSION = rf'{NUMBER}\.{NUMBER}\.{NUMBER}'
PLATFORMS = {
    'macos': ('macos.yml', 'EEVEE macOS preview', 'macOS', 'macos-v', 'EEVEE-{}-macOS-universal.zip'),
    'android': ('android-preview.yml', 'EEVEE Android preview', 'Android', 'android-v', 'EEVEE-Android-{}.apk'),
    'windows': ('windows-preview.yml', 'EEVEE Windows installer', 'Windows', 'v', 'EEVEE-Setup-{}.exe'),
}


def check(ok, why):
    if not ok:
        raise ValueError(why)


class Failure(Exception):
    def __init__(self, code, path):
        self.code = code
        super().__init__(f'GitHub HTTP {code} for {path.split("?")[0]}')


def api(path, method='GET', data=None, *, file=None, redirect=False, optional=False):
    # Only contact fixed GitHub endpoints with the repo credential.
    host = 'uploads.github.com' if file else 'api.github.com'
    conn = http.client.HTTPSConnection(host, timeout=600 if file else 60, blocksize=256 * 1024)
    headers = {'User-Agent': 'EEVEE-release', 'Authorization': 'Bearer ' + os.environ['GH_TOKEN'],
               'Accept': 'application/octet-stream' if redirect and path.startswith('/releases/assets/')
                         else 'application/vnd.github+json'}
    if file:
        headers.update({'Content-Type': 'application/octet-stream', 'Content-Length': str(os.fstat(file.fileno()).st_size)})
    elif data is not None:
        headers['Content-Type'] = 'application/json'
    try:
        conn.request(method, '/repos/' + REPO + path, file or (json.dumps(data).encode() if data is not None else None), headers)
        response = conn.getresponse()
        if redirect and response.status == 302:
            location = response.getheader('Location')
            check(location and location.startswith('https://'), 'Invalid download redirect')
            return location
        if optional and response.status == 404:
            return None
        if not 200 <= response.status < 300:
            raise Failure(response.status, path)
        return None if response.status == 204 else json.load(response)
    finally:
        conn.close()


def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def semver(value):
    check(re.fullmatch(VERSION + r'(?:-preview)?', value), 'Invalid version')
    return tuple(map(int, value.split('-')[0].split('.')))


def source(platform, sha):
    check(re.fullmatch('[a-f0-9]{40}', sha), 'Invalid commit')
    filename = {'android': 'android/app/build.gradle', 'windows': 'native/Setup.cs', 'macos': 'macos/Info.plist'}[platform]
    raw = base64.b64decode(api(f'/contents/{filename}?ref={sha}')['content'])
    if platform == 'macos':
        return plistlib.loads(raw)['CFBundleShortVersionString'], None
    text = raw.decode('utf-8-sig')
    if platform == 'android':
        version, = re.findall(r'''^\s*versionName\s+['"]([^'"]+)['"]''', text, re.M)
        code, = re.findall(r'^\s*versionCode\s+([0-9]+)\b', text, re.M)
        return version, int(code)
    version, = re.findall(r'AssemblyVersion\s*\(\s*"(' + VERSION + r')\.0"', text)
    return version, None


def verify_run(run, jobs, platform):
    filename, name = PLATFORMS[platform][:2]
    check(run['head_repository']['full_name'] == REPO and run['event'] in ('push', 'workflow_dispatch') and
          run['head_branch'] == platform and run['name'] == name and run['path'] == '.github/workflows/' + filename and
          run['status'] == 'completed' and run['conclusion'] == 'success', 'Untrusted or failed build')
    check(jobs and all(j['conclusion'] == 'success' and j['head_sha'] == run['head_sha'] for j in jobs),
          'Not all jobs succeeded at this commit')
    if platform == 'macos':
        check({j['name'].split(', ')[-1] for j in jobs} == {'arm64)', 'x86_64)'}, 'Both native Mac jobs are required')
    required = {
        'macos': ['Require native hardware', 'Test input, chat, snapshots', 'Check system registration'],
        'android': ['Build both ABIs', 'Verify manifest, APK signature', 'Run DeviceChecks'],
        'windows': ['Build and check x64', 'Verify the bundled license', 'Run offline input'],
    }[platform]
    for job in jobs:
        for prefix in required:
            check(any(step['name'].startswith(prefix) and step['conclusion'] == 'success' for step in job['steps']),
                  'Required check not passed: ' + prefix)


def build(platform, run_id):
    path = f'/actions/runs/{int(run_id)}'
    run = api(path)
    verify_run(run, api(path + '/jobs?filter=latest&per_page=100')['jobs'], platform)
    sha = run['head_sha']
    version, code = source(platform, sha)
    check(re.fullmatch(VERSION + ('-preview' if platform == 'android' else ''), version), 'Invalid version')
    name = PLATFORMS[platform][4].format(version)
    row, = [item for item in api(path + '/artifacts?per_page=100')['artifacts'] if item['name'] == name]
    check(not row['expired'] and row['workflow_run']['head_sha'] == sha and
          re.fullmatch('sha256:[0-9a-f]{64}', row['digest']) and 0 < row['size_in_bytes'] <= 1024**3,
          'Invalid or expired artifact')
    return sha, version, code, row


def download(row, path, *, asset=False):
    endpoint = f"/releases/assets/{int(row['id'])}" if asset else f"/actions/artifacts/{int(row['id'])}/zip"
    location = api(endpoint, redirect=True)
    with urllib.request.urlopen(location, timeout=120) as r, path.open('xb') as out:
        shutil.copyfileobj(r, out)
    check(path.stat().st_size == row['size' if asset else 'size_in_bytes'] and 'sha256:' + digest(path) == row['digest'],
          'Artifact SHA-256 mismatch')


def validate_mac(path, version):
    with zipfile.ZipFile(path) as z:
        check(not z.testzip() and all(not n.startswith('/') and '..' not in n.split('/') for n in z.namelist()),
              'Bad macOS archive')
        exe = 'EEVEE.app/Contents/MacOS/EEVEE'
        for item in ['install.sh', 'verify.sh', 'manage.sh', exe]:
            check((z.getinfo(item).external_attr >> 16) & 0o111, 'Executable permission missing')
        plist = plistlib.loads(z.read('EEVEE.app/Contents/Info.plist'))
        check(plist['CFBundleShortVersionString'] == version and
              plist['CFBundleIdentifier'] == 'com.epuir.inputmethod.EEVEE', 'Wrong Mac version or identifier')
        header = z.open(exe).read(80)
        magic, count = struct.unpack_from('>II', header)
        check(count == 2 and magic in (0xcafebabe, 0xcafebabf) and
              {struct.unpack_from('>I', header, 8 + i * (20 if magic == 0xcafebabe else 32))[0] for i in range(2)}
              == {0x1000007, 0x100000c}, 'Not a universal Mac binary')


def tag_for(platform, version):
    return PLATFORMS[platform][3] + version


def link(platform, version):
    return URL + '/releases/download/' + tag_for(platform, version) + '/' + PLATFORMS[platform][4].format(version)


def notes(platform, version, code, sha, run_id, checksum, *, local=False):
    if local:
        evidence = '此 APK 由维护者在本机构建。标签记录发布流程，GitHub 自动附带的源码压缩包不含本版开发中的源码。'
        if run_id:
            evidence += f'[签名、安装和输入法注册测试]({URL}/actions/runs/{run_id})'
    else:
        check(run_id, 'Build validation required')
        evidence = f'[测试记录]({URL}/actions/runs/{run_id}) · [构建提交]({URL}/commit/{sha})'
    if platform == 'macos':
        instructions = ('适用于 macOS 13 及以上，含 Apple 芯片和 Intel。下载下方通用 ZIP，完整解压，'
                        '在解压目录运行 `bash install.sh`。在系统设置的键盘选项中添加 EEVEE，'
                        '必要时重新登录，再运行 `bash verify.sh`。\n\n'
                        '预览包使用临时签名，未获 Apple 公证。实际键盘切换和权限需在自己的 Mac 上确认。'
                        f'[安装指南]({URL}/blob/macos/macos/README.md#安装)')
    elif platform == 'android':
        from sign_apk import CERTIFICATE
        instructions = (f'适用于 Android 8.0 及以上的 ARM64 和 x86_64 设备。版本代码 {code}。'
                        '下载下方 APK，安装后在系统键盘设置中启用伊布输入法。'
                        '本机调试版与公开预览版签名不同，不能直接覆盖。切换前请先备份个人资料，卸载应用会移除本地数据。'
                        f'\n\n预览版签名证书 SHA-256 `{CERTIFICATE}`。\n\n'
                        '包含阿里巴巴集团 FunAudioLLM / FunASR 团队的 [SenseVoiceSmall](https://github.com/QwenAudio/SenseVoice)，'
                        '使用 [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 提供的 INT8 ONNX 转换版，相关许可随 APK 提供。')
    else:
        instructions = '适用于 Windows 10 / 11 x64。下载安装程序，核对摘要后运行，按提示阅读许可并确认安装。此自动构建未作代码签名。'
    filename = PLATFORMS[platform][4].format(version)
    return (f'[下载 {filename}]({link(platform, version)})\n\n{instructions}\n\n'
            f'SHA-256 `{checksum}`\n\n{evidence} · [授权协议]({URL}/blob/main/LICENSE.md)')


def publish(platform, version, code, sha, run_id, path, *, stage_only=False):
    # No replacement of tags, releases, or assets. A retry may finish its own draft.
    tag = tag_for(platform, version)
    check(path.name == PLATFORMS[platform][4].format(version), 'Wrong package')
    checksum = digest(path)
    check(not stage_only or (run_id is None and platform == 'android'), 'Only local APKs may be staged')
    text = notes(platform, version, code, sha, run_id, checksum, local=stage_only)
    title = f'EEVEE {PLATFORMS[platform][2]} {version}' + (' 预览版' if platform == 'macos' else '')
    params = dict(tag_name=tag, name=title, target_commitish=sha, body=text, prerelease=platform != 'windows',
                  make_latest='true' if platform == 'windows' else 'false')
    release = api('/releases/tags/' + tag, optional=True)
    if not release:
        drafts = [d for d in api('/releases?per_page=100') if d['tag_name'] == tag and d['draft']]
        if drafts:
            release, = drafts
        else:
            ref = api('/git/ref/tags/' + tag, optional=True)
            check(not ref or ref['object']['sha'] == sha, 'Tag already points to another commit')
            release = api('/releases', 'POST', dict(params, draft=True))
    check(release['target_commitish'] == sha and (release['body'] or '').replace('\r\n', '\n') == text
          and release['prerelease'] == params['prerelease'] and
          all(a['name'] in (path.name, path.name + '.sha256') for a in release['assets']),
          'Release belongs to another build')
    endpoint = '/releases/' + str(release['id'])
    with tempfile.TemporaryDirectory() as tmp:
        hashes = Path(tmp) / (path.name + '.sha256')
        hashes.write_bytes(f'{checksum}  {path.name}\n'.encode())
        for item in [path, hashes]:
            asset = next((a for a in release['assets'] if a['name'] == item.name), None)
            if not asset:
                check(release['draft'], 'Published version is immutable')
                with item.open('rb') as f:
                    asset = api(endpoint + '/assets?name=' + item.name, 'POST', file=f)
            check(asset['state'] == 'uploaded' and asset['size'] == item.stat().st_size and
                  asset['digest'] == 'sha256:' + digest(item), 'Release asset failed verification')
    if stage_only:
        check(release['draft'], 'Expected an unpublished APK')
        return release['id']
    if release['draft']:
        api(endpoint, 'PATCH', dict(draft=False, make_latest=params['make_latest']))
    print('Published', tag, checksum)


def confirm_link(platform, version):
    release = api('/releases/tags/' + tag_for(platform, version))
    check(not release['draft'] and release['prerelease'] == (platform != 'windows'), 'Release is not public')
    installer, = [a for a in release['assets'] if a['browser_download_url'] == link(platform, version)]
    check(installer['size'] > 0 and installer['state'] == 'uploaded' and installer['digest'], 'Missing release asset')
    for attempt in range(5):
        try:
            request = urllib.request.Request(link(platform, version), headers={'Range': 'bytes=0-3'})
            with urllib.request.urlopen(request, timeout=60) as response:
                check(response.read(4).startswith(b'MZ' if platform == 'windows' else b'PK\x03\x04'),
                      'Invalid anonymous download')
            return
        except OSError:
            if attempt == 4:
                raise
            time.sleep(3 * (attempt + 1))


def active(text, platform):
    kind, prefix = PLATFORMS[platform][2:4]
    pattern = re.escape(URL + '/releases/tag/' + prefix) + '(' + VERSION + ('-preview' if platform == 'android' else '') + ')'
    match, = re.findall(r'<a href="' + pattern + r'">' + kind + ' ', text)
    check(text.count(link(platform, match)) >= 1, 'Homepage installer and version do not match')
    return match


def advance(text, platform, version, code):
    old = active(text, platform)
    if semver(version) <= semver(old):
        return text
    if platform == 'android':
        prev, = re.findall(r'<!-- android-version-code: ([0-9]+) -->', text)
        check(code and code > int(prev), 'Android versionCode must increase')
        text = text.replace('<!-- android-version-code: ' + prev + ' -->', f'<!-- android-version-code: {code} -->')
    kind = PLATFORMS[platform][2]
    # Replace only the download cards and installation instructions, not historical version records.
    changed = []
    for line in text.splitlines(keepends=True):
        if link(platform, old) in line:
            line = line.replace(old, version)
        elif '<a href="' + URL + '/releases/tag/' + tag_for(platform, old) + '">' + kind + ' ' in line:
            line = line.replace('/releases/tag/' + tag_for(platform, old) + '"',
                                '/releases/tag/' + tag_for(platform, version) + '"')
            line = line.replace('>' + kind + ' ' + old + '<', '>' + kind + ' ' + version + '<')
        changed.append(line)
    updated = ''.join(changed)
    check(active(updated, platform) == version and link(platform, old) not in updated, 'Homepage update failed')
    return updated


def readme(branch):
    item = api('/contents/README.md?ref=' + branch)
    return item['sha'], base64.b64decode(item['content']).decode('utf-8')


def update_home(branch, platform, version, code):
    # Contents API uses the previous blob ID as a compare-and-swap. Rebase
    # on concurrent README edits so independent platform releases never get lost.
    for attempt in range(5):
        sha, current = readme(branch)
        changed = advance(current, platform, version, code)
        if current == changed:
            return
        try:
            api('/contents/README.md', 'PUT', {
                'branch': branch, 'sha': sha,
                'message': f'下载入口更新至 {PLATFORMS[platform][2]} {version}',
                'content': base64.b64encode(changed.encode('utf-8')).decode('ascii')})
            return
        except Failure as error:
            if error.code != 409 or attempt == 4:
                raise
            time.sleep(2 + attempt)


def check_head(platform, sha):
    head = api('/branches/' + platform)['commit']['sha']
    if head != sha:
        diff = api(f'/compare/{sha}...{head}')
        check(diff['status'] == 'ahead' and len(diff['files']) < 300 and
              all(f['status'] != 'renamed' and (f['filename'] in ('README.md', platform + '/README.md') or
                  f['filename'].startswith('docs/home/')) for f in diff['files']),
              'Source changed after the tested build')


def refresh(platform, version, code, dry=False):
    confirm_link(platform, version)
    print('Verified anonymous download for', platform, version)
    if not dry:
        for branch in ['main', *PLATFORMS]:
            update_home(branch, platform, version, code)


def run(platform, run_id, dry=False):
    check(os.environ.get('GITHUB_REF') == 'refs/heads/main' and os.environ.get('GITHUB_REPOSITORY') == REPO,
          'Publishing requires the trusted main branch')
    sha, version, code, row = build(platform, run_id)
    _, text = readme('main')
    old = active(text, platform)
    if semver(version) < semver(old):
        print('Not publishing an older build', version)
        return
    candidate = advance(text, platform, version, code)
    if candidate != text or dry:
        check_head(platform, sha)
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / row['name']
            tested = path if platform != 'android' else path.with_name('tested.apk')
            download(row, tested)
            if platform == 'macos':
                validate_mac(path, version)
            elif platform == 'windows':
                with path.open('rb') as f:
                    check(f.read(2) == b'MZ', 'Invalid PE file')
            elif not dry:
                from sign_apk import sign
                bundle = json.loads(os.environ.pop('EEVEE_ANDROID_KEYSTORE'))
                # Do not inherit repository credentials in the Android tools.
                token = os.environ.pop('GH_TOKEN')
                try:
                    sign(tested, path, version, code, Path(os.environ['ANDROID_HOME']) / 'build-tools/35.0.0', bundle)
                finally:
                    os.environ['GH_TOKEN'] = token
            if dry:
                print('Validated build for', version)
                if candidate == text:
                    refresh(platform, version, code, dry=True)
                return
            check_head(platform, sha)
            publish(platform, version, code, sha, run_id, path)
    # Publishing finished before README updates. An idempotent rerun repairs
    # links on any remaining branch without changing previously released bytes.
    refresh(platform, version, code, dry)


if __name__ == '__main__':
    run(sys.argv[1], int(sys.argv[2]), '--check' in sys.argv[3:])
