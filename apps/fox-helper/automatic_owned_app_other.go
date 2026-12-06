//go:build !android && !windows

package main

import (
	"context"

	"dicodeping/fox/internal/proxy"
)

func automaticFoxOwnerSupported() bool { return false }

func openOwnedAppChannel(setup, life context.Context, reply ownedFoxHandoff) (*proxy.OwnedAppChannel, error) {
	return nil, &ProviderError{Code: "warp_unavailable", Message: "Automatic WARP is unavailable for this Fox helper."}
}
