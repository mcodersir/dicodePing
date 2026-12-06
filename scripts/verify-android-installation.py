#!/usr/bin/env python3
"""Exercise the signed public release via Android PackageInstaller (no test/downgrade flags)."""
import argparse,pathlib,subprocess,json,time,re
from android_install_identity import verify_identity
parser=argparse.ArgumentParser()
parser.add_argument('--candidate',type=pathlib.Path)
parser.add_argument('--alternate',type=pathlib.Path)
parser.add_argument('--version', default='4.9.2')
parser.add_argument('--code', type=int, default=45920100)
parser.add_argument('--baselines', nargs='*', default=['4.8.0','4.9.0','4.9.1','4.9.2'])
parser.add_argument('--package', default='ir.dicode.ping.fdroid')
parser.add_argument('--remote', action='store_true')
parser.add_argument('--no-data-fixture', action='store_true')
parser.add_argument('--upgrade-data-fixture', type=pathlib.Path)
parser.add_argument('--verify-exact-replacement', action='store_true',
                    help='verify installed standalone APK hash, exact version and retained UID (disposable emulator only)')
args=parser.parse_args()
if args.verify_exact_replacement and (not args.candidate or args.package != 'ir.dicode.ping.fdroid'):
    parser.error('exact replacement proof requires a standalone sideload candidate')
root=pathlib.Path('install-check'); root.mkdir(exist_ok=True); package=args.package; results=[]
if args.upgrade_data_fixture and (not args.candidate or package != 'ir.dicode.ping.fdroid' or args.no_data_fixture):
    parser.error('real data fixture needs the signed sideload candidate and a disposable retained-data test')
needs_data_fixture = bool(args.baselines or args.alternate) and not args.no_data_fixture
def adb(*args):
    r=subprocess.run(['adb',*args],text=True,encoding='utf-8',errors='replace',stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=100)
    print('adb',' '.join(args),'exit',r.returncode,'\n'+r.stdout,flush=True)
    return r
def real_data(phase, receipt):
    subprocess.run(['bash','tools/qa/android-upgrade-data/run.sh',phase,str(receipt)],check=True,timeout=140)
    results.append({'scenario': f'{phase} synthetic encrypted Fox vault/MMKV/subscription/profile: {receipt.stem}', 'success': True})

last_verified_receipt = None
candidate_uid = None

def exact_identity(apk, *, expected_version=None, prior_uid=None):
    uid = verify_identity(adb, package, apk, expected_version=expected_version, prior_uid=prior_uid)
    results.append({'scenario': 'exact installed APK bytes and package identity: ' + apk.name, 'success': True})
    return uid

if args.verify_exact_replacement:
    qemu = adb('shell', 'getprop', 'ro.kernel.qemu')
    if qemu.returncode or qemu.stdout.strip() != '1':
        parser.error('exact replacement proof requires a disposable emulator')

try:
    if not args.verify_exact_replacement:
        adb('shell','getprop')
    page_size = adb('shell','getconf','PAGE_SIZE').stdout.strip()
    if 'ps16k' in __import__('os').environ.get('DICODE_INSTALL_TARGET',''):
        assert page_size == '16384', 'Installation gate did not boot a 16 KB kernel'
    results.append({'scenario': 'device page size', 'success': page_size in ('4096', '16384'), 'output': page_size})
    if args.candidate:
        assert args.candidate.is_file()
    if args.candidate and needs_data_fixture:
        adb('root'); adb('wait-for-device')
    for previous in [None]+args.baselines:
        adb('uninstall',package)
        marker='/data/user/0/'+package+'/files/upgrade-fixture'
        receipt = None
        if args.upgrade_data_fixture and previous and re.fullmatch(r'5\.1\.[0123](?:-[A-Za-z0-9-]+)?', previous):
            receipt = root / ('upgrade-data-' + previous + '.txt')
            assert args.upgrade_data_fixture.is_file() and not receipt.exists()

        prior_uid = None
        if previous:
            baseline = root/(previous+'.apk')
            r=adb('install','--no-streaming',str(baseline))
            results.append({'scenario':'baseline '+previous,'success':r.returncode==0,'output':r.stdout})
            if args.verify_exact_replacement:
                assert r.returncode == 0, 'Cannot prove an upgrade without the baseline installation'
                prior_uid = exact_identity(baseline)
            if args.candidate and needs_data_fixture and r.returncode==0:
                adb('shell','am','start','-W','-n',package+'/com.v2ray.ang.ui.main.MainActivity')
                adb('shell','am','force-stop',package)
                r=adb('shell','sh','-c',f"'mkdir -p {marker.rsplit('/',1)[0]} && echo keep-my-data > {marker}'")
                assert r.returncode==0,'Cannot create upgrade preservation fixture'
                if receipt:
                    fixture_install = adb('install','--no-streaming','-r',str(args.upgrade_data_fixture))
                    assert fixture_install.returncode == 0, 'Install the separate officially signed test APK'
                    real_data('seed', receipt)

        r=adb('install','--no-streaming','-r',str(args.candidate or root/'4.9.2.apk'))
        results.append({'scenario':args.version+' '+('fresh' if previous is None else 'upgrade from '+previous),'success':r.returncode==0,'output':r.stdout})
        if args.verify_exact_replacement and r.returncode:
            raise RuntimeError('Android rejected the exact candidate APK')
        if r.returncode==0:
            if args.verify_exact_replacement:
                candidate_uid = exact_identity(args.candidate, expected_version=(args.code, args.version), prior_uid=prior_uid)
            elif args.candidate:
                info=adb('shell','dumpsys','package',package)
                assert f'versionCode={args.code} ' in info.stdout and f'versionName={args.version}' in info.stdout
            if args.candidate:
                if previous and needs_data_fixture:
                    assert 'keep-my-data' in adb('shell','cat',marker).stdout,'Upgrade lost existing app data'
                if receipt:
                    real_data('verify', receipt)
                    last_verified_receipt = receipt

            if args.candidate and previous is None and needs_data_fixture:
                r=adb('shell','sh','-c',f"'mkdir -p {marker.rsplit('/',1)[0]} && echo keep-my-data > {marker}'")
                assert r.returncode==0, 'Cannot create fresh-install data fixture'
            launch=adb('shell','am','start','-W','-n',package+'/com.v2ray.ang.ui.main.MainActivity')
            if args.candidate:
                assert launch.returncode==0 and 'Status: ok' in launch.stdout,'Release activity could not start'
                time.sleep(3)
                assert adb('get-state').returncode==0, 'Emulator disconnected/rebooted after launch; app crash is not established'
                assert adb('shell','pidof',package).returncode==0,'Release process exited after launch; inspect app logcat'
                if args.version == '5.0.5':
                    import re, xml.etree.ElementTree as ET
                    def screen_nodes():
                        adb('shell','uiautomator','dump','/sdcard/dicode-setup.xml')
                        content=adb('shell','cat','/sdcard/dicode-setup.xml').stdout
                        return ET.fromstring(content[content.index('<?xml'):]).iter('node')
                    nodes=list(screen_nodes())
                    welcome=any('Welcome to DicodePing' in n.get('text','') for n in nodes)
                    assert welcome, 'First launch after this upgrade did not show language/theme setup'
                    button=next(n for n in nodes if 'Continue' in n.get('text',''))
                    x1,y1,x2,y2=map(int,re.findall(r'\d+',button.get('bounds','')))
                    assert adb('shell','input','tap',str((x1+x2)//2),str((y1+y2)//2)).returncode==0
                    time.sleep(2)
                    adb('shell','am','force-stop',package)
                    adb('shell','am','start','-W','-n',package+'/com.v2ray.ang.ui.main.MainActivity')
                    time.sleep(2)
                    assert not any('Welcome to DicodePing' in n.get('text','') for n in screen_nodes()), 'Appearance setup repeated after completion'
                    results.append({'scenario':'5.0.5 appearance setup appears once after install/upgrade', 'success':True})

                if args.remote:
                    for key in ['KEYCODE_DPAD_DOWN', 'KEYCODE_DPAD_RIGHT', 'KEYCODE_DPAD_UP', 'KEYCODE_BACK']:
                        assert adb('shell','input','keyevent',key).returncode==0
                    assert adb('shell','pidof',package).returncode==0,'TV app crashed during remote navigation'
            adb('shell','am','force-stop',package)
            if receipt:
                # Language synchronization and startup migrations run in the real Activity.
                real_data('verify', receipt)
    if args.alternate:
        r=adb('install','--no-streaming','-r',str(args.alternate))
        results.append({'scenario':'switch APK architecture without downgrade','success':r.returncode==0,'output':r.stdout})
        assert r.returncode==0 and 'keep-my-data' in adb('shell','cat',marker).stdout
        if args.verify_exact_replacement:
            assert candidate_uid is not None, 'No verified install to replace'
            exact_identity(args.alternate, expected_version=(args.code, args.version), prior_uid=candidate_uid)
        # This is the same installation as the last successful baseline, not a reset.
        if args.upgrade_data_fixture and last_verified_receipt and receipt == last_verified_receipt:
            real_data('verify', last_verified_receipt)
            launch=adb('shell','am','start','-W','-n',package+'/com.v2ray.ang.ui.main.MainActivity')
            assert launch.returncode==0 and 'Status: ok' in launch.stdout, 'Replacement APK could not start'
            time.sleep(3)
            assert adb('shell','pidof',package).returncode==0, 'Replacement APK exited after launch'
            adb('shell','am','force-stop',package)
            real_data('verify', last_verified_receipt)

finally:
    (root/'installation-results.json').write_text(json.dumps(results,indent=2))
    log=subprocess.run(['adb','logcat','-d'],text=True,encoding='utf-8',errors='replace',stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=60);(root/'package-manager-logcat.txt').write_text(log.stdout)
assert results and all(r['success'] for r in results),'A signed release could not be installed; see installation-results.json'
print('PASS signed published APK: fresh installation and upgrades',flush=True)
