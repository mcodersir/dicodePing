package com.v2ray.ang.core;

import java.util.Objects;
import java.util.function.IntPredicate;

/** Generation-scoped protection gate. State decisions are independent of Android IO. */
final class FoxGatewayProtectSession {
    static final int REQUEST = 0x41, DENIED = 0x42, PROTECTED = 0x43;

    private final int uid;
    private final IntPredicate protector;
    private boolean closed;
    private int pid;

    FoxGatewayProtectSession(int uid, IntPredicate protector) {
        this.uid = uid;
        this.protector = Objects.requireNonNull(protector);
    }

    synchronized boolean authorize(int childPid) {
        if (closed || pid != 0 || childPid <= 0) return false;
        pid = childPid;
        return true;
    }

    synchronized boolean owns(int peerUid, int peerPid) {
        return !closed && pid > 0 && uid == peerUid && pid == peerPid;
    }

    synchronized int request(int peerUid, int peerPid, int request, int fd) {
        if (!owns(peerUid, peerPid) || request != REQUEST || fd < 0) return DENIED;
        return protector.test(fd) ? PROTECTED : DENIED;
    }

    synchronized void close() { closed = true; }
}
