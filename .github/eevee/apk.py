"""APK-only releases. No checkout of Android source or access to signing keys on this path."""
import hashlib
import os
from pathlib import Path
import re
import sys

from release import (REPO, URL, PLATFORMS, VERSION, active, advance, api, check, digest, download,
                     notes, publish, readme, refresh, semver, tag_for)
from sign_apk import verify


def inspect(path):
    # Android tools have no reason to inherit an API token.
    token = os.environ.pop('GH_TOKEN')
    try:
        version, code, _ = verify(path, Path(os.environ['ANDROID_HOME']) / 'build-tools/35.0.0')
        check(re.fullmatch(VERSION + '-preview', version), 'Invalid Android version')
        return version, code
    finally:
        os.environ['GH_TOKEN'] = token


def stage(path):
    version, code = inspect(path)
    _, text = readme('main')
    check(advance(text, 'android', version, code) != text, 'Already published or superseded')
    sha = api('/branches/android')['commit']['sha']
    release_id = publish('android', version, code, sha, None, path, stage_only=True)
    print('Draft ID', release_id)
    api('/actions/workflows/android-apk.yml/dispatches', 'POST',
        {'ref': 'main', 'inputs': {'release_id': str(release_id), 'publish': True}})
    print('Check', URL + '/actions/workflows/android-apk.yml')


def candidate(identifier):
    release = api('/releases/' + str(int(identifier)))
    check(release['prerelease'] and re.fullmatch('android-v' + VERSION + '-preview', release['tag_name']),
          'Expected an Android preview')
    version = release['tag_name'].removeprefix('android-v')
    name = PLATFORMS['android'][4].format(version)
    assets = {a['name']: a for a in release['assets']}
    check(set(assets) == {name, name + '.sha256'} and all(a['state'] == 'uploaded' for a in assets.values()),
          'Unexpected release files')
    row = assets[name]
    check(0 < row['size'] <= 1024**3 and re.fullmatch('sha256:[a-f0-9]{64}', row['digest']), 'Bad APK asset')
    checksum = row['digest'][7:]
    expected = hashlib.sha256(f'{checksum}  {name}\n'.encode()).hexdigest()
    check(assets[name + '.sha256']['digest'] == 'sha256:' + expected, 'Wrong checksum file')
    return release, version, row, checksum


def prepare(identifier):
    _, version, row, checksum = candidate(identifier)
    apk = Path(os.environ['RUNNER_TEMP']) / 'candidate.apk'
    download(row, apk, asset=True)
    actual, code = inspect(apk)
    check(version == actual and checksum == digest(apk), 'Unexpected downloaded APK')
    with open(os.environ['GITHUB_OUTPUT'], 'a', encoding='utf-8') as out:
        print(f'code={code}\nchecksum={checksum}', file=out)
    print('Checked official APK', version, code, checksum)


def promote(identifier, code, tested):
    release, version, _, checksum = candidate(identifier)
    check(tested == checksum, 'The APK changed during testing')
    _, text = readme('main')
    check(semver(version) >= semver(active(text, 'android')), 'Superseded version')
    changed = advance(text, 'android', version, code)
    if release['draft']:
        check(changed != text, 'Version already published')
        sha = release['target_commitish']
        check(re.fullmatch('[0-9a-f]{40}', sha) and (release['body'] or '').replace('\r\n', '\n') ==
              notes('android', version, code, sha, None, checksum, local=True), 'Unexpected draft')
        check(not api('/git/ref/tags/' + tag_for('android', version), optional=True), 'Tag already exists')
        body = notes('android', version, code, sha, int(os.environ['GITHUB_RUN_ID']), checksum, local=True)
        api('/releases/' + str(release['id']), 'PATCH', dict(draft=False, make_latest='false', body=body))
    refresh('android', version, code)


if __name__ == '__main__':
    mode, identifier = sys.argv[1:]
    if mode == 'stage':
        stage(Path(identifier))
    else:
        check(os.environ.get('GITHUB_REF') == 'refs/heads/main' and os.environ.get('GITHUB_REPOSITORY') == REPO,
              'Expected the trusted main branch')
        if mode == 'prepare':
            prepare(identifier)
        elif mode == 'promote':
            promote(identifier, int(os.environ['TESTED_CODE']), os.environ['TESTED_SHA256'])
        else:
            raise ValueError('Unknown mode')
