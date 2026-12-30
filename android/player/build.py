"""Compile only the offline player, with no dependency on the main application or its signing key."""
import base64
import os
import json
import struct
import xml.etree.ElementTree as ET
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

sdk, jdk, dest = map(Path, sys.argv[1:])
here = Path(__file__).parent
tools = sdk / 'build-tools' / '35.0.0'
platform = sdk / 'platforms' / 'android-35' / 'android.jar'
aapt = tools / ('aapt2.exe' if os.name == 'nt' else 'aapt2')
assets = dest / 'assets' / 'player'
assets.mkdir(parents=True, exist_ok=True)

def run(*args):
    subprocess.run(list(map(str, args)), check=True)

with tempfile.TemporaryDirectory() as directory:
    tmp = Path(directory)
    # Reserve a drawable resource id. The APK writer supplies the actual icon on device.
    icon = tmp / 'res' / 'drawable-nodpi' / 'icon.png'
    icon.parent.mkdir(parents=True)
    icon.write_bytes(base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII='))
    android = '{http://schemas.android.com/apk/res/android}'
    ET.register_namespace("android", android[1:-1])

    def template(name, overlay=False, wallpaper=False, rule=False):
        target = assets / name
        target.mkdir(exist_ok=True)
        manifest = ET.parse(here / 'AndroidManifest.xml').getroot()
        app = manifest.find('application')
        for perm in manifest.findall('uses-permission'):
            window = perm.get(android + 'name') == 'android.permission.SYSTEM_ALERT_WINDOW'
            if not (overlay or rule) or (window and not overlay):
                manifest.remove(perm)
        for service in app.findall('service'):
            wall = service.get(android + 'name').endswith('.LiveWallpaper')
            if (wall and not wallpaper) or (not wall and not (overlay or rule)):
                app.remove(service)
        if not wallpaper:
            manifest.remove(manifest.find('uses-feature'))
        ET.ElementTree(manifest).write(tmp / 'AndroidManifest.xml', encoding='utf-8')
        run(aapt, 'link', '-I', platform, '--manifest', tmp / 'AndroidManifest.xml',
            '-o', tmp / 'stub.apk', tmp / 'res.zip')
        with zipfile.ZipFile(tmp / 'stub.apk') as stub:
            save(stub, target, manifest, wallpaper)

    def save(stub, target, manifest, wallpaper):
        for name in ('AndroidManifest.xml', 'resources.arsc'):
            (target / (name + '.bin')).write_bytes(stub.read(name))
        if wallpaper:
            (target / 'wallpaper.xml.bin').write_bytes(stub.read('res/xml/wallpaper.xml'))
        if 'res/drawable-nodpi-v4/icon.png' not in stub.namelist():
            raise ValueError('Unexpected drawable location: ' + repr(stub.namelist()))

        # Only these fixed slots may change. Fail the build on aapt format changes.
        xml = stub.read('AndroidManifest.xml')
        package = manifest.get('package').encode('utf-16le')
        label = manifest.find('application').get(android + 'label').encode('utf-16le')
        version = struct.pack('<I', int(manifest.get(android + 'versionCode')))

        def offset(data, value):
            if data.count(value) != 1:
                raise ValueError('Invalid APK template slot')
            return data.index(value)

        slots = dict(package=offset(xml, package), table=offset(stub.read('resources.arsc'), package),
                     size=len(package), label=offset(xml, label), capacity=len(label),
                     version=offset(xml, version))
        if struct.unpack_from('<H', xml, slots['label'] - 2)[0] * 2 != len(label):
            raise ValueError('Expected a short UTF-16 manifest label')
        (target / 'slots.json').write_text(json.dumps(slots), encoding='ascii')

    run(aapt, 'compile', '--dir', tmp / 'res', '-o', tmp / 'res.zip')
    template('plain')
    template('rule', rule=True)
    template('floating', overlay=True)
    xml = tmp / 'res/xml/wallpaper.xml'
    xml.parent.mkdir()
    xml.write_bytes((here / 'wallpaper.xml').read_bytes())
    run(aapt, 'compile', '--dir', tmp / 'res', '-o', tmp / 'res.zip')
    template('wall', wallpaper=True)
    template('effects', overlay=True, wallpaper=True)

    classes = tmp / 'classes'
    classes.mkdir()
    shared = here.parent / 'app/src/main/java/ime/eevee'
    common = ('EffectProgram', 'EffectPainter', 'EffectView', 'EffectLandscape', 'SynthMixer', 'SynthOutput',
              'TiltInput', 'MiniSpec', 'MiniState', 'MiniMath', 'SensorStream', 'SensorFrame', 'MiniAutomation')
    sources = [shared / (name + '.java') for name in common]
    run(jdk / 'bin' / 'javac', '--release', '17', '-encoding', 'UTF-8', '-g:none', '-classpath',
        platform, '-d', classes, *sorted((here / 'src').rglob('*.java')), *sources)
    run(jdk / 'bin' / 'java', '-cp', tools / 'lib' / 'd8.jar', 'com.android.tools.r8.D8',
        '--min-api', '26', '--lib', platform, '--output', tmp, *sorted(classes.rglob('*.class')))
    (assets / 'classes.dex.bin').write_bytes((tmp / 'classes.dex').read_bytes())
