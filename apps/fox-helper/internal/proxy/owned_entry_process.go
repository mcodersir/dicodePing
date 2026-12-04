package proxy

import (
	"context"
	"encoding/binary"
	"io"
)

// beginOwnedEntryProcess verifies the hello received from the exact child's
// inherited stdout, then releases it to accept one OPEN on stdin. The native
// process is not allowed to publish app readiness: Mozilla TLS/authenticated
// traffic are verified independently after this handshake.
func beginOwnedEntryProcess(setup, life context.Context, expectedPID uint32, childOut io.ReadCloser, childIn io.WriteCloser) (*ownedEntryPipe, error) {
	if childOut == nil || childIn == nil {
		return nil, errEntryProtocol
	}
	p := newOwnedEntryPipe(childOut, childIn)
	if expectedPID == 0 {
		p.close()
		return nil, errEntryProtocol
	}
	if err := setup.Err(); err != nil {
		p.close()
		return nil, err
	}
	if err := life.Err(); err != nil {
		p.close()
		return nil, err
	}
	result := make(chan error, 1)
	go func() {
		const helloMagic uint32 = 0x44504631
		const goByte byte = 0x44
		var hello [8]byte
		_, err := io.ReadFull(childOut, hello[:])
		if err != nil || binary.BigEndian.Uint32(hello[:4]) != helloMagic ||
			binary.BigEndian.Uint32(hello[4:]) != expectedPID {
			result <- errEntryProtocol
			return
		}
		result <- writeEntryAll(childIn, []byte{goByte})
	}()
	var err error
	select {
	case err = <-result:
	case <-setup.Done():
		err = setup.Err()
	case <-life.Done():
		err = life.Err()
	}
	if err == nil {
		err = setup.Err()
	}
	if err == nil {
		err = life.Err()
	}
	if err != nil {
		p.close()
		return nil, err
	}
	go func() {
		select {
		case <-p.stop:
		case <-life.Done():
			p.close()
		}
	}()
	return p, nil
}
