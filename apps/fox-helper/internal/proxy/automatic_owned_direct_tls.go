package proxy

import (
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"net"
	"net/url"

	utls "github.com/refraction-networking/utls"
)

// Both hello attempts authenticate the same Mozilla endpoint. Keep this
// error policy separate from the stock helper, which still retries its
// ordinary TLS dial through the existing dialUpstreamTLS function.
func dialOwnedDirectTLS(ctx context.Context, proxyURL *url.URL, proxyHost string) (net.Conn, *watchedConn, error) {
	name := proxyURL.Hostname()
	goHello := func(ctx context.Context) (net.Conn, *watchedConn, error) {
		return upstreamHandshake(ctx, proxyHost, name, goHandshake)
	}
	if upstreamGoTLS.Load() {
		return goHello(ctx)
	}
	return retryOwnedDirectHello(ctx, func(ctx context.Context) (net.Conn, *watchedConn, error) {
		return upstreamHandshake(ctx, proxyHost, name, firefoxHandshake)
	}, goHello)
}

type ownedTLSHello func(context.Context) (net.Conn, *watchedConn, error)

func retryOwnedDirectHello(ctx context.Context, firefox, goHello ownedTLSHello) (net.Conn, *watchedConn, error) {
	firstCtx, cancel := firefoxContext(ctx)
	conn, raw, first := firefox(firstCtx)
	cancel()
	var handshake *upstreamHandshakeError
	if first == nil || ctx.Err() != nil || certificateRejected(first) || !errors.As(first, &handshake) {
		return conn, raw, first
	}
	conn, raw, second := goHello(ctx)
	if second == nil || certificateRejected(second) || errors.Is(first, context.DeadlineExceeded) {
		return conn, raw, second
	}
	// The first TLS reply was not a timeout. Do not lose that fact when a
	// subsequent connection or hello times out (or fails to connect).
	return nil, nil, first
}

func certificateRejected(err error) bool {
	var goCert *tls.CertificateVerificationError
	var firefoxCert *utls.CertificateVerificationError
	var invalid x509.CertificateInvalidError
	var hostname x509.HostnameError
	var unknown x509.UnknownAuthorityError
	return errors.As(err, &goCert) || errors.As(err, &firefoxCert) ||
		errors.As(err, &invalid) || errors.As(err, &hostname) || errors.As(err, &unknown)
}
