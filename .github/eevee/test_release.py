import base64
import hashlib
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import apk
import release as r


SHA = 'a' * 40
VERSIONS = {'windows': '2.99.1', 'macos': '2.99.17', 'android': '0.21.1-preview'}


def homepage():
    buttons, notes = [], []
    for p, v in VERSIONS.items():
        kind = r.PLATFORMS[p][2]
        buttons.append(f'<a href="{r.link(p, v)}"><img alt="{kind} {v}"></a>')
        notes.append(f'<a href="{r.URL}/releases/tag/{r.tag_for(p, v)}">{kind} {v}</a>')
    return '\n'.join(buttons + [' · '.join(notes), '<!-- android-version-code: 32 -->', 'History 2.99.1'])


class Rules(unittest.TestCase):
    def test_version_buttons(self):
        text = homepage()
        for p, version in [('windows', '2.99.10'), ('macos', '3.0.0'), ('android', '0.22.0-preview')]:
            text = r.advance(text, p, version, 33)
            self.assertEqual(r.active(text, p), version)
            self.assertIn(r.link(p, version), text)
            self.assertEqual(text, r.advance(text, p, version, 33))
            self.assertEqual(text, r.advance(text, p, VERSIONS[p], 32))
        self.assertIn('History 2.99.1', text)
        self.assertIn('android-version-code: 33', text)
        self.assertNotIn('2.99.100', text)

    def test_mismatched_buttons_and_reused_code(self):
        with self.assertRaises(ValueError):
            r.advance(homepage(), 'android', '0.22.0-preview', 32)
        with self.assertRaises(ValueError):
            r.active(homepage().replace('.exe', '.txt'), 'windows')

    @patch('release.time.sleep')
    @patch('release.api')
    def test_concurrent_homepage_update(self, api, _):
        def response(body):
            return dict(sha='x', content=base64.b64encode(body.encode()).decode())
        api.side_effect = [response(homepage()), r.Failure(409, '/'), response(homepage() + ' edits'), {}]
        r.update_home('main', 'macos', '2.99.18', None)
        body = base64.b64decode(api.call_args.args[2]['content']).decode()
        self.assertTrue(body.endswith(' edits'))
        self.assertEqual(r.active(body, 'macos'), '2.99.18')

    def test_mac_requires_both_native_jobs_and_trusted_source(self):
        run = dict(head_sha=SHA, head_repository=dict(full_name=r.REPO), event='push', head_branch='macos',
                   status='completed', conclusion='success', path='.github/workflows/macos.yml',
                   name='EEVEE macOS preview')
        jobs = [dict(head_sha=SHA, name=f'preview (runner, {cpu})', conclusion='success',
                     steps=[dict(name=s, conclusion='success') for s in
                            ['Require native hardware', 'Test input, chat, snapshots', 'Check system registration']])
                for cpu in ['arm64', 'x86_64']]
        r.verify_run(run, jobs, 'macos')
        for change in [dict(event='pull_request'), dict(head_branch='windows'), dict(conclusion='failure'),
                       dict(head_repository=dict(full_name='a/fork')), dict(path='.github/workflows/other.yml')]:
            with self.assertRaises(ValueError):
                r.verify_run(dict(run, **change), jobs, 'macos')
        for job in [None, dict(jobs[1], head_sha='different'), dict(jobs[1], conclusion='failure'),
                    dict(jobs[1], steps=[])]:
            with self.assertRaises(ValueError):
                r.verify_run(run, jobs[:1] + ([job] if job else []), 'macos')

    @patch('release.api')
    def test_stale_source_blocked(self, api):
        api.side_effect = [{'commit': {'sha': 'b' * 40}},
                           dict(status='ahead', files=[dict(filename='src/app.cs', status='modified')])]
        with self.assertRaises(ValueError):
            r.check_head('windows', SHA)

    @patch('release.publish')
    @patch('release.update_home')
    @patch('release.confirm_link')
    @patch('release.readme', return_value=('blob', homepage()))
    @patch('release.build', return_value=(SHA, '2.99.17', None, {}))
    @patch.dict(os.environ, GITHUB_REPOSITORY=r.REPO, GITHUB_REF='refs/heads/main')
    def test_repair_only_after_download(self, build, readme, confirm, update, publish):
        confirm.side_effect = OSError()
        with self.assertRaises(OSError):
            r.run('macos', 42)
        update.assert_not_called()
        confirm.side_effect = None
        r.run('macos', 42)
        self.assertEqual(update.call_count, 4)
        publish.assert_not_called()


class Draft(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name) / 'EEVEE-Android-0.22.0-preview.apk'
        self.path.write_bytes(b'fixture')
        self.release = None
        self.corrupt = False

    def request(self, path, method='GET', data=None, *, file=None, optional=False):
        if optional:
            return None
        if path.startswith('/releases?'):
            return [self.release] if self.release else []
        if method == 'POST' and path == '/releases':
            self.release = dict(data, id=7, assets=[])
        elif file:
            self.assertTrue(self.release['draft'])
            body = file.read()
            value = hashlib.sha256(body).hexdigest()
            item = dict(state='uploaded', name=Path(file.name).name, size=len(body),
                        digest='sha256:' + ('0' * 64 if self.corrupt else value))
            self.release['assets'].append(item)
            return item
        elif method == 'PATCH':
            self.assertEqual(len(self.release['assets']), 2)
            self.release.update(data)
        else:
            self.assertEqual(path, '/releases/7')
        return self.release

    def publish(self, local=False):
        with patch('release.api', self.request):
            return r.publish('android', '0.22.0-preview', 33, SHA, None if local else 42, self.path, stage_only=local)

    def test_verified_release(self):
        self.publish()
        self.assertFalse(self.release['draft'])
        self.assertEqual(self.release['make_latest'], 'false')

    def test_bad_digest_leaves_draft(self):
        self.corrupt = True
        with self.assertRaises(ValueError):
            self.publish()
        self.assertTrue(self.release['draft'])

    @patch('apk.refresh')
    @patch('apk.readme', return_value=('blob', homepage()))
    @patch.dict(os.environ, GITHUB_RUN_ID='101')
    def test_apk_requires_same_emulator_tested_bytes(self, readme, refresh):
        identifier = self.publish(local=True)
        self.assertTrue(self.release['draft'])
        with patch('apk.api', self.request):
            with self.assertRaises(ValueError):
                apk.promote(identifier, 33, '0' * 64)
            self.assertTrue(self.release['draft'])
            refresh.assert_not_called()
            apk.promote(identifier, 33, r.digest(self.path))
        self.assertFalse(self.release['draft'])
        self.assertIn('actions/runs/101', self.release['body'])
        refresh.assert_called_once_with('android', '0.22.0-preview', 33)
