package proxy

import (
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"io"
	"net"
	"syscall"
	"testing"
	"time"

	utls "github.com/refraction-networking/utls"
)

func TestAutomaticOwnedDirectAuthenticationCannotTurnIntoReachability(t *testing.T) {
	invalid := x509.HostnameError{}
	testCases := []struct {
		name      string
		first     error
		second    error
		goCalled  bool
		eligible  bool
		wantError error
	}{
		{"Firefox certificate is terminal", &upstreamHandshakeError{&utls.CertificateVerificationError{Err: invalid}}, syscall.ECONNREFUSED, false, false, nil},
		{"Go certificate is terminal after TLS timeout", &upstreamHandshakeError{context.DeadlineExceeded}, &upstreamHandshakeError{&tls.CertificateVerificationError{Err: invalid}}, true, false, nil},
		{"malformed first cannot become dial timeout", &upstreamHandshakeError{io.ErrUnexpectedEOF}, context.DeadlineExceeded, true, false, io.ErrUnexpectedEOF},
		{"malformed first cannot become dial refusal", &upstreamHandshakeError{io.ErrUnexpectedEOF}, syscall.ECONNREFUSED, true, false, io.ErrUnexpectedEOF},
		{"socket refusal inside TLS is not dial refusal", &upstreamHandshakeError{context.DeadlineExceeded}, &upstreamHandshakeError{syscall.ECONNREFUSED}, true, false, syscall.ECONNREFUSED},
		{"real dial refusal after a TLS timeout", &upstreamHandshakeError{context.DeadlineExceeded}, syscall.ECONNREFUSED, true, true, syscall.ECONNREFUSED},
		{"genuine direct dial failure", syscall.EHOSTUNREACH, nil, false, true, syscall.EHOSTUNREACH},
		{"genuine double TLS timeout", &upstreamHandshakeError{context.DeadlineExceeded}, &upstreamHandshakeError{context.DeadlineExceeded}, true, true, context.DeadlineExceeded},
		{"user cancellation does not qualify", context.Canceled, nil, false, false, context.Canceled},
	}
	for _, tc := range testCases {
		t.Run(tc.name, func(t *testing.T) {
			ctx, cancel := context.WithTimeout(context.Background(), time.Second)
			defer cancel()
			called := false
			_, _, err := retryOwnedDirectHello(ctx, func(context.Context) (net.Conn, *watchedConn, error) {
				return nil, nil, tc.first
			}, func(context.Context) (net.Conn, *watchedConn, error) {
				called = true
				return nil, nil, tc.second
			})
			if called != tc.goCalled || err == nil || canTryOwnedCarrier(err) != tc.eligible ||
				(tc.wantError != nil && !errors.Is(err, tc.wantError)) {
				t.Fatalf("Go hello called=%v; error type=%T, WARP eligible=%v", called, err, canTryOwnedCarrier(err))
			}
		})
	}
}
