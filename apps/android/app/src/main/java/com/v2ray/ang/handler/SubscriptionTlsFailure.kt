package com.v2ray.ang.handler

import java.security.cert.CertPathValidatorException
import java.security.cert.CertificateException
import javax.net.ssl.SSLException
import javax.net.ssl.SSLPeerUnverifiedException

/** Classifies only failure types: never includes URLs, provider headers, or peer details. */
internal enum class SubscriptionTlsFailure {
    CERTIFICATE, HANDSHAKE;

    companion object {
        fun from(error: Throwable): SubscriptionTlsFailure? {
            val causes = generateSequence(error) { it.cause }.take(12).toList()
            return when {
                causes.any { it is SSLPeerUnverifiedException || it is CertificateException || it is CertPathValidatorException } -> CERTIFICATE
                causes.any { it is SSLException } -> HANDSHAKE
                else -> null
            }
        }
    }
}
