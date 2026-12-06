package logx

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

// Paths in the log do not carry the name of the person's account.
func TestUserNameHidden(t *testing.T) {
	mask := newUserMask([]string{"Sam-Laptop", "Sam-Laptop", "a", ""})
	for in, want := range map[string]string{
		`data_dir=C:\Users\Sam-Laptop\AppData\Local\Programs\Firefox VPN Client\user-data`: `data_dir=C:\Users\****\AppData\Local\Programs\Firefox VPN Client\user-data`,
		`path=C:/Users/Sam-Laptop/x and /home/Sam-Laptop/.config, /Users/Sam-Laptop`:       `path=C:/Users/****/x and /home/****/.config, /Users/****`,
		`account Sam-Laptop signed in`: `account Sam-Laptop signed in`, // not a path
		`C:\Users\a\x`:                 `C:\Users\a\x`,                 // too short to hide
	} {
		if got := mask.Replace(in); got != want {
			t.Errorf("%q:\n got %q\nwant %q", in, got, want)
		}
	}
}

// The logger hides this computer's own account name.
func TestLoggerHidesUserName(t *testing.T) {
	home, err := os.UserHomeDir()
	name := filepath.Base(home)
	parent := filepath.Base(filepath.Dir(home))
	if err != nil || len(name) < 2 || (parent != "Users" && parent != "home" && parent != "users") {
		t.Skip("no home folder under Users or home")
	}
	var b strings.Builder
	SetOutput(&b)
	defer SetOutput(os.Stderr)
	Info("dir=%s", filepath.Join(home, "data"))
	if strings.Contains(b.String(), name) || !strings.Contains(b.String(), hiddenUser) {
		t.Fatalf("logged %q", b.String())
	}
}
