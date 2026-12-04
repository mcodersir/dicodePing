//go:build android

package main

import (
	"context"

	"dicodeping/fox/internal/proxy"
)

func automaticFoxOwnerSupported() bool { return true }

func openOwnedAppChannel(setup, life context.Context, reply ownedFoxHandoff) (*proxy.OwnedAppChannel, error) {
	return proxy.OpenAndroidOwnedAppChannel(setup, life, reply.SocketName, reply.OwnerPID, *reply.OwnerUID)
}
