#!/usr/bin/env python3
"""Verify the pinned source and the exact reviewed integration adaptations."""
import pathlib,hashlib,json
root=pathlib.Path(__file__).resolve().parents[1]/'apps/fox-helper'
pin=json.loads((root/'UPSTREAM.json').read_text())
assert pin['commit']=='dbceb19e266d6e771a42dd1f144bc6d3a4e39dcc'
for name,digest in pin['files'].items():
    data=(root/'internal'/name).read_bytes()
    if name in pin['adapted_files']:
        assert hashlib.sha256(data).hexdigest()==pin['adapted_files'][name],name
    else:
        data=data.replace(b'dicodeping/fox/internal/',b'github.com/armanlife/arman-vpn-client/core/internal/')
        assert hashlib.sha256(data).hexdigest()==digest,name
assert pin['adapted_files'].keys() <= pin['files'].keys()
for name, digest in pin.get('local_adaptation_tests', {}).items():
    assert name not in pin['files'], name
    assert hashlib.sha256((root/'internal'/name).read_bytes()).hexdigest() == digest, name
backports = pin.get('selective_backports', {})
for name, digest in backports.get('files', {}).items():
    assert hashlib.sha256((root / 'internal' / name).read_bytes()).hexdigest() == digest, name
assert (root/'LICENSE-ArmanVPN.txt').read_text().startswith('                    GNU GENERAL PUBLIC LICENSE')
assert 'fxa.OAuthTokenDirect' in (root/'main.go').read_text() and 'proxy.NewController' in (root/'main.go').read_text()
print('PASS pinned Arman v1.0.24 source, OAuth recovery, WARP/edge integration and attribution:',len(pin['files']),'files')
