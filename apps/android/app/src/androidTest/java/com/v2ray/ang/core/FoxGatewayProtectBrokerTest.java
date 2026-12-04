package com.v2ray.ang.core;

import android.net.LocalSocket;
import android.net.LocalSocketAddress;
import android.os.Process;
import android.system.Os;
import android.system.OsConstants;
import androidx.test.ext.junit.runners.AndroidJUnit4;
import org.junit.Test;
import org.junit.runner.RunWith;

import java.io.FileDescriptor;
import java.util.concurrent.atomic.AtomicInteger;
import static org.junit.Assert.*;
import static com.v2ray.ang.core.FoxGatewayProtectSession.*;

@RunWith(AndroidJUnit4.class)
public final class FoxGatewayProtectBrokerTest {
    @Test public void actualAndroidFdExchangeClosesCopiesAndRequiresPositiveDecision() throws Exception {
        AtomicInteger hits = new AtomicInteger();
        try (FoxGatewayProtectBroker broker = new FoxGatewayProtectBroker(Process.myUid(), fd -> {
            assertTrue(fd >= 0);
            return hits.incrementAndGet() == 2;
        })) {
            broker.authorizeAndRun(Process.myPid());
            assertEquals(DENIED, request(broker, null));
            FileDescriptor[] pipe = Os.pipe();
            try {
                assertEquals(DENIED, request(broker, pipe));
                assertEquals(DENIED, request(broker, new FileDescriptor[]{pipe[0]}));
            } finally { for (FileDescriptor fd : pipe) Os.close(fd); }

            FileDescriptor gateway = Os.socket(OsConstants.AF_INET, OsConstants.SOCK_DGRAM, 0);
            try {
                assertEquals(DENIED, request(broker, new FileDescriptor[]{gateway}));
                assertEquals(PROTECTED, request(broker, new FileDescriptor[]{gateway}));
                assertNotNull(Os.getsockname(gateway));
            } finally { Os.close(gateway); }
            assertEquals(2, hits.get());
        }
    }

    private static int request(FoxGatewayProtectBroker broker, FileDescriptor[] descriptors) throws Exception {
        try (LocalSocket client = new LocalSocket()) {
            client.connect(new LocalSocketAddress(broker.socketName(), LocalSocketAddress.Namespace.ABSTRACT));
            client.setSoTimeout(2000);
            if (descriptors != null) client.setFileDescriptorsForSend(descriptors);
            client.getOutputStream().write(REQUEST);
            return client.getInputStream().read();
        }
    }
}
