#!/usr/bin/env python3
"""Build the auditable Fox helper from this release's source (no prebuilt downloads)."""
import argparse, hashlib, json, os, pathlib, platform, shutil, subprocess
from verify_elf_alignment import verify_elf
ROOT = pathlib.Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--rid', choices=['win-x64', 'win-x86', 'linux-x64', 'osx-x64', 'osx-arm64'])
parser.add_argument('--android', action='store_true')
parser.add_argument('--android9-proof-abi', choices=['arm64-v8a', 'armeabi-v7a', 'x86_64'])
parser.add_argument('--android-api', type=int)
parser.add_argument('--abis', nargs='+', choices=['arm64-v8a', 'armeabi-v7a', 'x86_64', 'x86'])
parser.add_argument('--version', default='5.1.97')
parser.add_argument('--output', type=pathlib.Path, required=True)
args = parser.parse_args()
if args.android9_proof_abi and not args.android:
    parser.error('--android9-proof-abi requires --android')
android_api = args.android_api or (28 if args.android9_proof_abi else 29)
go = os.environ.get('DICODE_GO', 'go')
assert subprocess.check_output([go, 'version'], text=True).split()[2] == 'go1.27.3', 'Use the pinned Go 1.27.3 toolchain'
versions = {}
def build(goos, arch, output, android=False):
    env = os.environ.copy(); env.update(GOOS=goos, GOARCH=arch, CGO_ENABLED='0', GOTOOLCHAIN='local')
    if arch == 'arm': env['GOARM'] = '7'
    extra = []
    if android:
        extra = ['-buildmode=pie']; env['CGO_ENABLED'] = '1'
        ndk = pathlib.Path(os.environ.get('NDK_HOME') or pathlib.Path(os.environ['ANDROID_HOME']) / 'ndk/29.0.14206865')
        triple = {'arm64':'aarch64-linux-android', 'arm':'armv7a-linux-androideabi', 'amd64':'x86_64-linux-android', '386':'i686-linux-android'}[arch]
        host = 'darwin-x86_64' if platform.system() == 'Darwin' else 'linux-x86_64'
        cc = ndk / 'toolchains/llvm/prebuilt' / host / 'bin' / (triple + f'{android_api}-clang')
        assert cc.is_file(), f'Pinned Android NDK 29 (API {android_api}) is required'; env['CC'] = str(cc)
    output = output.resolve(); output.parent.mkdir(parents=True, exist_ok=True)
    ldflags = f'-s -w -buildid= -X main.version={args.version}'
    if android:
        ldflags += ' -extldflags=-Wl,-z,max-page-size=16384'
    subprocess.run([go, 'build', '-trimpath', f'-ldflags={ldflags}', *extra, '-o', str(output), '.'], cwd=ROOT/'apps/fox-helper', env=env, check=True)
    if android:
        abi = output.parent.name
        verify_elf(output.read_bytes(), abi, str(output))
    output.chmod(0o755)
    versions[str(output.relative_to(args.output.resolve()))] = {'version':args.version, 'go':'1.27.3', 'sha256':hashlib.sha256(output.read_bytes()).hexdigest()}
if args.android:
    selected_abis = set(args.abis) if args.abis else ({args.android9_proof_abi} if args.android9_proof_abi else {'arm64-v8a', 'armeabi-v7a', 'x86_64', 'x86'})
    for abi, arch in [('arm64-v8a','arm64'),('armeabi-v7a','arm'),('x86_64','amd64'),('x86','386')]:
        if abi in selected_abis:
            build('android', arch, args.output/abi/'libdicodefox.so', True)
    legal = ROOT/'apps/android/app/src/main/assets/fox'; legal.mkdir(parents=True, exist_ok=True)
else:
    assert args.rid
    goos, arch = {'win-x64':('windows','amd64'), 'win-x86':('windows','386'), 'linux-x64':('linux','amd64'), 'osx-x64':('darwin','amd64'), 'osx-arm64':('darwin','arm64')}[args.rid]
    build(goos, arch, args.output/('dicode-fox.exe' if goos == 'windows' else 'dicode-fox')); legal = args.output
for name in ['LICENSE-FoxyVPN.txt', 'LICENSE-ArmanVPN.txt', 'NOTICE.md', 'UPSTREAM.json']: shutil.copy2(ROOT/'apps/fox-helper'/name, legal/name)
goroot = pathlib.Path(subprocess.check_output([go, 'env', 'GOROOT'], text=True).strip())
shutil.copy2(goroot/'LICENSE', legal/'LICENSE-Go.txt')
shutil.copy2(ROOT/'LICENSE', legal/'LICENSE-DicodePing.txt')
(legal/'runtime-versions.json').write_text(json.dumps(versions, indent=2)+'\n')
print(f'Built Fox {args.version}:', ', '.join(versions))
