#!/usr/bin/env python3
"""Bundle the independent sing-box engine. The Fox engine is deliberately unchanged."""
import argparse, hashlib, json, os, pathlib, platform, shutil, subprocess, tarfile, tempfile, urllib.request, zipfile
from verify_elf_alignment import verify_elf

ROOT = pathlib.Path(__file__).resolve().parents[1]
pins = json.loads((ROOT / os.environ.get('DICODE_RUNTIME_PINS', 'scripts/runtime-pins-5.1.9.json')).read_text())['singbox']
parser = argparse.ArgumentParser()
parser.add_argument('--rid', choices=['win-x64', 'win-x86', 'linux-x64', 'osx-x64', 'osx-arm64'])
parser.add_argument('--android', action='store_true')
parser.add_argument('--android-api', type=int, default=29)
parser.add_argument('--abis', nargs='+', choices=['arm64-v8a', 'armeabi-v7a', 'x86_64', 'x86'])
parser.add_argument('--release-build', action='store_true')
parser.add_argument('--output', type=pathlib.Path, required=True)
args = parser.parse_args()
if not args.android and not args.rid: parser.error('--rid or --android is required')
if args.release_build:
    version = pins['version']
    if not args.android:
        suffix = {
            'win-x64': 'windows-amd64.zip',
            'win-x86': 'windows-386-legacy-windows-7.zip',
            'linux-x64': 'linux-amd64.tar.gz',
            'osx-x64': 'darwin-amd64.tar.gz',
            'osx-arm64': 'darwin-arm64.tar.gz',
        }[args.rid]
        name = f'sing-box-{version}-{suffix}'
        release = json.loads(subprocess.check_output(
            ['gh', 'api', f'repos/SagerNet/sing-box/releases/tags/v{version}'],
            text=True,
        ))
        asset = next(a for a in release['assets'] if a['name'] == name)
        digest = (asset.get('digest') or '').removeprefix('sha256:')
        if len(digest) != 64 or any(char not in '0123456789abcdef' for char in digest):
            raise RuntimeError(f'Missing release SHA-256 for {name}')
        if pins["assets"][args.rid]["name"] != name or pins["assets"][args.rid]["sha256"] != digest:
            raise RuntimeError(f"sing-box release digest does not match reviewed pin: {name}")
        legacy_pin = pins["assets"].get("win-x64-legacy")
        pins['assets'] = {args.rid: {
            'name': name,
            'url': f'https://github.com/SagerNet/sing-box/releases/download/v{version}/{name}',
            'sha256': digest,
        }}
        if args.rid == 'win-x64':
            legacy_name = f'sing-box-{version}-windows-amd64-legacy-windows-7.zip'
            legacy_asset = next(a for a in release['assets'] if a['name'] == legacy_name)
            legacy_digest = (legacy_asset.get('digest') or '').removeprefix('sha256:')
            if len(legacy_digest) != 64 or any(char not in '0123456789abcdef' for char in legacy_digest):
                raise RuntimeError(f'Missing release SHA-256 for {legacy_name}')
            if not legacy_pin or legacy_pin['name'] != legacy_name or legacy_pin['sha256'] != legacy_digest:
                raise RuntimeError(f'sing-box legacy release digest differs from reviewed pin: {legacy_name}')
            pins['assets']['win-x64-legacy'] = {
                'name': legacy_name,
                'url': f'https://github.com/SagerNet/sing-box/releases/download/v{version}/{legacy_name}',
                'sha256': legacy_digest,
            }
selected_abis = set(args.abis) if args.abis else {'arm64-v8a', 'armeabi-v7a', 'x86_64', 'x86'}
platforms = [a for a in ('arm64-v8a', 'armeabi-v7a', 'x86_64', 'x86') if a in selected_abis] if args.android else [args.rid]
if args.android:
    # Upstream prebuilt executables still use 4 KB LOAD alignment. Build the
    # exact pinned source with NDK linking so 16 KB Android can load every ABI.
    source = ROOT / 'native-upstream-singbox'
    if not source.exists(): subprocess.run(['git', 'init', '-q', str(source)], check=True)
    subprocess.run(['git', '-C', str(source), 'fetch', '--depth', '1', 'https://github.com/SagerNet/sing-box.git', pins['source_commit']], check=True)
    subprocess.run(['git', '-C', str(source), 'checkout', '--detach', 'FETCH_HEAD'], check=True)
    if subprocess.check_output(['git', '-C', str(source), 'rev-parse', 'HEAD'], text=True).strip() != pins['source_commit']:
        raise RuntimeError('sing-box source commit mismatch')
    ndk = pathlib.Path(os.environ.get('NDK_HOME') or pathlib.Path(os.environ['ANDROID_HOME']) / 'ndk/29.0.14206865')
    host = 'darwin-x86_64' if platform.system() == 'Darwin' else 'linux-x86_64'
    for rid, arch, triple in [('arm64-v8a','arm64','aarch64-linux-android'), ('armeabi-v7a','arm','armv7a-linux-androideabi'), ('x86_64','amd64','x86_64-linux-android'), ('x86','386','i686-linux-android')]:
        if rid not in selected_abis:
            continue
        target = (args.output / rid / 'libsingbox.so').resolve(); target.parent.mkdir(parents=True, exist_ok=True)
        env = os.environ.copy(); env.update(GOOS='android', GOARCH=arch, CGO_ENABLED='1', GOARM='7', CC=str(ndk / 'toolchains/llvm/prebuilt' / host / 'bin' / (triple+f'{args.android_api}-clang')))
        subprocess.run(['go','build','-mod=readonly','-trimpath','-buildmode=pie','-tags=with_gvisor,with_quic,with_wireguard,with_utls,with_clash_api', '-ldflags=-s -w -buildid= -extldflags=-Wl,-z,max-page-size=16384 -X github.com/sagernet/sing-box/constant.Version='+pins['version'],'-o',str(target),'./cmd/sing-box'],cwd=source,env=env,check=True)
        verify_elf(target.read_bytes(), rid, str(target))
        target.chmod(0o755)
        print(f'Built 16 KB sing-box (API {args.android_api}):', rid)
    legal=ROOT/'apps/android/app/src/main/assets/singbox';legal.mkdir(parents=True,exist_ok=True)
    shutil.copy2(ROOT/'licenses/LICENSE-sing-box',legal/'LICENSE.txt')
    (legal/'runtime-versions.json').write_text(json.dumps({'version':pins['version'],'source_commit':pins['source_commit']},indent=2)+'\n')
    raise SystemExit(0)
for rid in platforms:
    asset = pins['assets'][rid]
    with tempfile.TemporaryDirectory() as directory:
        work = pathlib.Path(directory)
        archive = work / asset['name']
        urllib.request.urlretrieve(asset['url'], archive)
        if hashlib.sha256(archive.read_bytes()).hexdigest() != asset['sha256']:
            raise RuntimeError('sing-box checksum mismatch: ' + asset['name'])
        extracted = work / 'unpacked'
        if archive.suffix == '.zip':
            with zipfile.ZipFile(archive) as bundle: bundle.extractall(extracted)
        else:
            with tarfile.open(archive) as bundle: bundle.extractall(extracted, filter='data')
        name = 'sing-box.exe' if rid.startswith('win-') else 'sing-box'
        source = next(extracted.rglob(name), None)
        if source is None: raise RuntimeError('sing-box executable missing')
        target = args.output / rid / 'libsingbox.so' if args.android else args.output / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, target); target.chmod(0o755)
        if args.android:
            verify_elf(target.read_bytes(), rid, str(target))
        else:
            result = subprocess.run([str(target.resolve()), 'version'], capture_output=True, text=True, check=True, timeout=20)
            if pins['version'] not in result.stdout: raise RuntimeError('sing-box version mismatch')
        metadata = {'version': pins['version'], 'asset_sha256': asset['sha256'], 'sha256': hashlib.sha256(target.read_bytes()).hexdigest()}
        (target.parent / ('singbox-runtime.json' if args.android else 'runtime-versions.json')).write_text(json.dumps(metadata, indent=2)+'\n')
        # Keep license attribution with every native binary distribution.
        shutil.copy2(ROOT / 'licenses/LICENSE-sing-box', target.parent / 'LICENSE-sing-box.txt')
        print('Verified and staged', asset['name'])
if not args.android and args.rid == 'win-x64' and 'win-x64-legacy' in pins['assets']:
    legacy_asset = pins['assets']['win-x64-legacy']
    with tempfile.TemporaryDirectory() as directory:
        work = pathlib.Path(directory)
        archive = work / legacy_asset['name']
        urllib.request.urlretrieve(legacy_asset['url'], archive)
        if hashlib.sha256(archive.read_bytes()).hexdigest() != legacy_asset['sha256']:
            raise RuntimeError('sing-box legacy checksum mismatch: ' + legacy_asset['name'])
        extracted = work / 'unpacked'
        with zipfile.ZipFile(archive) as bundle: bundle.extractall(extracted)
        source = next(extracted.rglob('sing-box.exe'), None)
        if source is None: raise RuntimeError('sing-box legacy executable missing')
        legacy_target = args.output / 'legacy' / 'sing-box.exe'
        legacy_target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, legacy_target); legacy_target.chmod(0o755)
        result = subprocess.run([str(legacy_target.resolve()), 'version'], capture_output=True, text=True, check=True, timeout=20)
        if pins['version'] not in result.stdout: raise RuntimeError('sing-box legacy version mismatch')
        shutil.copy2(ROOT / 'licenses/LICENSE-sing-box', legacy_target.parent / 'LICENSE-sing-box.txt')
        print('Verified and staged', legacy_asset['name'])
