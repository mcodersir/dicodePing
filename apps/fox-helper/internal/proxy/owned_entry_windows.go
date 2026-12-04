package proxy

import (
	"context"
	"io"
	"os"

	"golang.org/x/sys/windows"
)

// OpenWindowsOwnedAppChannel accepts only a local named pipe served by the
// exact desktop owner. The owner separately verifies our process and DACL,
// then sends the one-byte ownership acknowledgement before provider OPEN.
func OpenWindowsOwnedAppChannel(setup, life context.Context, name string, ownerPID int) (*OwnedAppChannel, error) {
	if !validOwnedAppChannelName(name) || ownerPID <= 0 || uint64(ownerPID) > 0xffffffff || ownerPID == os.Getpid() {
		return nil, errEntryProtocol
	}
	if err := setup.Err(); err != nil {
		return nil, err
	}
	if err := life.Err(); err != nil {
		return nil, err
	}
	path, err := windows.UTF16PtrFromString(`\\.\pipe\` + name)
	if err != nil {
		return nil, errEntryProtocol
	}
	h, err := windows.CreateFile(path, windows.GENERIC_READ|windows.GENERIC_WRITE, 0, nil, windows.OPEN_EXISTING,
		windows.FILE_FLAG_OVERLAPPED|windows.SECURITY_SQOS_PRESENT|windows.SECURITY_IDENTIFICATION, 0)
	if err != nil {
		return nil, errEntryProtocol
	}
	var server uint32
	if err = windows.GetNamedPipeServerProcessId(h, &server); err != nil || server != uint32(ownerPID) {
		_ = windows.CloseHandle(h)
		return nil, errEntryProtocol
	}
	pipe := os.NewFile(uintptr(h), "private Fox entry")
	if pipe == nil {
		_ = windows.CloseHandle(h)
		return nil, errEntryProtocol
	}
	p := newOwnedEntryPipe(pipe, pipe)
	success := false
	defer func() {
		if !success {
			p.close()
		}
	}()
	stopSetup := context.AfterFunc(setup, p.close)
	defer stopSetup()
	stopLife := context.AfterFunc(life, p.close)
	var reply [1]byte
	if _, err = io.ReadFull(pipe, reply[:]); err != nil || reply[0] != 0x46 ||
		!stopSetup() || setup.Err() != nil || life.Err() != nil {
		stopLife()
		return nil, errEntryProtocol
	}
	go func() { <-p.stop; stopLife() }()
	success = true
	return &OwnedAppChannel{pipe: p}, nil
}
