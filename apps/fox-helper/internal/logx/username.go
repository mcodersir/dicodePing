package logx

import (
	"os"
	"path/filepath"
	"strings"
	"sync"
)

// hiddenUser stands in the log for the name of the person's account on the
// computer, which the paths under their home folder carry
// (C:\Users\<name>\..., /home/<name>/...): a log a user posts publicly
// should not name them.
const hiddenUser = "****"

var userMask = sync.OnceValue(func() *strings.Replacer {
	var names []string
	if home, err := os.UserHomeDir(); err == nil {
		names = append(names, filepath.Base(home))
	}
	names = append(names, os.Getenv("USERNAME"), os.Getenv("USER"))
	return newUserMask(names)
})

// newUserMask replaces each name where it follows a home folder's parent.
func newUserMask(names []string) *strings.Replacer {
	var pairs []string
	seen := map[string]bool{}
	for _, name := range names {
		// A name of one letter, or "." from a home folder at a drive's
		// root, would hide more than the name.
		if len(name) < 2 || name == ".." || seen[name] {
			continue
		}
		seen[name] = true
		for _, parent := range []string{`\Users\`, `/Users/`, `/home/`, `\users\`} {
			pairs = append(pairs, parent+name, parent+hiddenUser)
		}
	}
	return strings.NewReplacer(pairs...)
}

// hideUserName is s with the account's name taken out of its paths.
func hideUserName(s string) string {
	return userMask().Replace(s)
}
