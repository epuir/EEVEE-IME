"""Re-sign an already tested preview. Run only from trusted main, never the build branch."""
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import zipfile

CERTIFICATE = 'e0c2a1938451043c3df503f130d6b4cb57572392292d0402d6f1bba1c2e54f83'


def require(value, message):
    if not value:
        raise ValueError(message)


def payload(apk):
    content = {}
    with zipfile.ZipFile(apk) as archive:
        for member in archive.infolist():
            name = member.filename
            if re.fullmatch(r'META-INF/(?:MANIFEST\.MF|[^/]+\.(?:RSA|DSA|EC|SF))', name, re.I):
                continue
            require(name not in content and member.file_size < 512 * 1024 * 1024, 'Bad APK entry')
            with archive.open(member) as stream:
                content[name] = hashlib.file_digest(stream, 'sha256').digest()
    for name in ['AndroidManifest.xml', 'classes.dex', 'lib/arm64-v8a/libeeveepinyin.so',
                 'lib/x86_64/libeeveepinyin.so', 'assets/licenses/SenseVoiceSmall.md']:
        require(name in content, 'Missing APK component')
    return content


def sdk(tools):
    java = Path(os.environ['JAVA_HOME']) / 'bin' / ('java.exe' if os.name == 'nt' else 'java')
    return [java, '-jar', tools / 'lib/apksigner.jar'], tools / ('aapt2.exe' if os.name == 'nt' else 'aapt2')


def verify(apk, tools, *, official=True):
    signer, aapt = sdk(tools)
    result = subprocess.check_output(signer + ['verify', '--print-certs', apk], encoding='utf-8')
    if official:
        require(re.findall(r'Signer #\d+ certificate SHA-256 digest: ([0-9a-f]+)', result) == [CERTIFICATE],
                'Signer mismatch')
    badging = subprocess.check_output([aapt, 'dump', 'badging', apk], encoding='utf-8', errors='replace')
    app = re.match(r"package: name='ime.eevee' versionCode='([1-9][0-9]*)' versionName='([0-9.]+-preview)'", badging)
    require(app and 'application-debuggable' not in badging, 'Wrong package, version or build type')
    return app[2], int(app[1]), payload(apk)


def sign(source, destination, version, code, tools, bundle):
    require(not destination.exists(), 'Refusing to overwrite an APK')
    signer, _ = sdk(tools)
    baseline = verify(source, tools, official=False)
    require(baseline[:2] == (version, int(code)), 'Unexpected Android version')
    require(bundle['fingerprint'] == CERTIFICATE, 'Unexpected signing identity')
    with tempfile.TemporaryDirectory() as tmp:
        key = Path(tmp) / 'preview.p12'
        key.write_bytes(base64.b64decode(bundle['p12'], validate=True))
        key.chmod(0o600)
        # No shell, no password on the command line or in the signing log.
        subprocess.run(signer + ['sign', '--ks', key, '--ks-type', 'PKCS12',
                                  '--ks-key-alias', 'eevee-android-preview',
                                  '--ks-pass', 'env:STORE_PASS', '--key-pass', 'env:STORE_PASS',
                                  '--v4-signing-enabled', 'false', '--out', destination, source],
                       env=dict(os.environ, STORE_PASS=bundle['pass']), check=True, stdin=subprocess.DEVNULL)
    require(verify(destination, tools) == baseline, 'Signing changed APK payload')
    print('APK verified. Signing certificate SHA-256', CERTIFICATE)


if __name__ == '__main__':
    credentials = json.loads(os.environ.pop('EEVEE_ANDROID_KEYSTORE'))
    sign(Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3], sys.argv[4],
         Path(os.environ['ANDROID_HOME']) / 'build-tools/35.0.0', credentials)
