package com.v2ray.ang.core;

import java.util.concurrent.atomic.AtomicInteger;
import static com.v2ray.ang.core.FoxGatewayProtectSession.*;

public final class FoxGatewayProtectSessionTest {
    private static void verify(boolean allowed) {
        if (!allowed) throw new AssertionError("gateway protection policy failed");
    }

    public static void main(String[] args) {
        AtomicInteger calls = new AtomicInteger();
        FoxGatewayProtectSession session = new FoxGatewayProtectSession(12001, fd -> {
            verify(fd == 15);
            return calls.incrementAndGet() == 2;
        });
        verify(session.request(12001, 42, REQUEST, 15) == DENIED && calls.get() == 0);
        verify(!session.authorize(0) && session.authorize(42) && !session.authorize(43));
        verify(session.request(12002, 42, REQUEST, 15) == DENIED && calls.get() == 0);
        verify(session.request(12001, 43, REQUEST, 15) == DENIED && calls.get() == 0);
        verify(session.request(12001, 42, 0, 15) == DENIED && calls.get() == 0);
        verify(session.request(12001, 42, REQUEST, -1) == DENIED && calls.get() == 0);
        verify(session.request(12001, 42, REQUEST, 15) == DENIED && calls.get() == 1);
        verify(session.request(12001, 42, REQUEST, 15) == PROTECTED && calls.get() == 2);
        session.close();
        verify(!session.authorize(42));
        verify(session.request(12001, 42, REQUEST, 15) == DENIED && calls.get() == 2);
        System.out.println("PASS protection generation, peer, descriptor, denial and revocation");
    }
}
