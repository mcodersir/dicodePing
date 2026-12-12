package warp

import (
	"context"
	"errors"
	"fmt"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"
)

// identityFile is the engine's MASQUE identity in its folder: the keys
// Cloudflare's WARP API registered for this device.
const identityFile = "aether-masque.toml"

// HasIdentity reports whether the engine's folder dir holds an identity, so
// starting it needs no call to the WARP API.
func HasIdentity(dir string) bool {
	info, err := os.Stat(filepath.Join(dir, identityFile))
	return err == nil && info.Size() > 0
}

// Register makes the engine register an identity in dir and exit, with no
// scan and no tunnel (--register masque), so WARP is ready to start the day
// the network needs it, also where the WARP API is blocked by then. With
// upstream (a socks5:// URL) the calls go through that proxy: the core's
// own, which reaches Mozilla. It is passed in the environment, not the
// command line, since it may carry the proxy's login. An identity already
// there is kept.
func Register(ctx context.Context, dir, upstream string) error {
	bin, ok := Binary()
	if !ok {
		return errors.New("the WARP engine is not part of this build")
	}
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return err
	}
	cmd := exec.CommandContext(ctx, bin, "--register", "masque")
	cmd.Dir = dir
	var extra []string
	if upstream != "" {
		extra = append(extra, "AETHER_UPSTREAM="+upstream)
	}
	cmd.Env = engineEnv(bin, extra...)
	cmd.WaitDelay = 5 * time.Second
	hideWindow(cmd)
	hide := []string{}
	if upstream != "" {
		hide = append(hide, upstream)
		if u, err := url.Parse(upstream); err == nil && u.User != nil {
			if password, ok := u.User.Password(); ok && password != "" {
				hide = append(hide, password)
			}
		}
	}
	out, err := cmd.CombinedOutput()
	if err != nil {
		return fmt.Errorf("%w: %s", err, lastLine(string(out), hide...))
	}
	if !HasIdentity(dir) {
		return fmt.Errorf("no identity was saved: %s", lastLine(string(out), hide...))
	}
	return nil
}

// lastLine is the engine's last line of output, without its timestamp and
// with hide (the upstream URL and its password) left out.
func lastLine(out string, hide ...string) string {
	lines := strings.Split(strings.TrimSpace(stripANSI(out)), "\n")
	line := engineMessage(strings.TrimSpace(lines[len(lines)-1]))
	for _, h := range hide {
		line = strings.ReplaceAll(line, h, "<hidden>")
	}
	if line == "" {
		return "no output"
	}
	return line
}
