package com.v2ray.ang.dto

import com.google.gson.JsonDeserializationContext
import com.google.gson.JsonDeserializer
import com.google.gson.JsonElement
import com.google.gson.JsonObject
import com.v2ray.ang.dto.V2rayNShareItem.V2rayNProtocolExtraShareItem
import com.v2ray.ang.dto.V2rayNShareItem.V2rayNTransportExtraShareItem
import java.lang.reflect.Type

/**
 * Reads the v2rayN/PattN interchange schema through immutable constructors.
 * Gson still handles primitive conversions, nested objects and JSON nulls,
 * but it no longer has to mutate final fields on Android or the host JVM.
 */
internal object V2rayNShareJson {
    private inline fun <reified T : Any> JsonObject.field(
        context: JsonDeserializationContext,
        name: String,
    ): T? = get(name)?.let { context.deserialize<T>(it, T::class.javaObjectType) }

    class V2rayNShareItemReader : JsonDeserializer<V2rayNShareItem> {
        override fun deserialize(json: JsonElement, typeOfT: Type, context: JsonDeserializationContext): V2rayNShareItem {
            val fields = json.asJsonObject
            return V2rayNShareItem(
                IndexId = fields.field(context, "IndexId"),
                ConfigType = fields.field(context, "ConfigType"),
                ConfigVersion = fields.field(context, "ConfigVersion"),
                Subid = fields.field(context, "Subid"),
                IsSub = fields.field(context, "IsSub"),
                PreSocksPort = fields.field(context, "PreSocksPort"),
                Remarks = fields.field(context, "Remarks"),
                Address = fields.field(context, "Address"),
                Port = fields.field(context, "Port"),
                Password = fields.field(context, "Password"),
                Username = fields.field(context, "Username"),
                Network = fields.field(context, "Network"),
                StreamSecurity = fields.field(context, "StreamSecurity"),
                AllowInsecure = fields.field(context, "AllowInsecure"),
                Sni = fields.field(context, "Sni"),
                Alpn = fields.field(context, "Alpn"),
                Fingerprint = fields.field(context, "Fingerprint"),
                CipherSuites = fields.field(context, "CipherSuites"),
                DialMode = fields.field(context, "DialMode"),
                PublicKey = fields.field(context, "PublicKey"),
                ShortId = fields.field(context, "ShortId"),
                SpiderX = fields.field(context, "SpiderX"),
                Mldsa65Verify = fields.field(context, "Mldsa65Verify"),
                CertSha = fields.field(context, "CertSha"),
                EchConfigList = fields.field(context, "EchConfigList"),
                EchOutbound = fields.field(context, "EchOutbound"),
                VerifyPeerCertByName = fields.field(context, "VerifyPeerCertByName"),
                Finalmask = fields.field(context, "Finalmask"),
                ProtoExtraObj = fields.field(context, "ProtoExtraObj"),
                TransportExtraObj = fields.field(context, "TransportExtraObj"),
            )
        }
    }

    class V2rayNProtocolExtraShareItemReader : JsonDeserializer<V2rayNProtocolExtraShareItem> {
        override fun deserialize(json: JsonElement, typeOfT: Type, context: JsonDeserializationContext): V2rayNProtocolExtraShareItem {
            val fields = json.asJsonObject
            return V2rayNProtocolExtraShareItem(
                AlterId = fields.field(context, "AlterId"),
                VmessSecurity = fields.field(context, "VmessSecurity"),
                Flow = fields.field(context, "Flow"),
                VlessEncryption = fields.field(context, "VlessEncryption"),
                SsMethod = fields.field(context, "SsMethod"),
                WgPublicKey = fields.field(context, "WgPublicKey"),
                WgPresharedKey = fields.field(context, "WgPresharedKey"),
                WgInterfaceAddress = fields.field(context, "WgInterfaceAddress"),
                WgReserved = fields.field(context, "WgReserved"),
                WgMtu = fields.field(context, "WgMtu"),
                SalamanderPass = fields.field(context, "SalamanderPass"),
                UpMbps = fields.field(context, "UpMbps"),
                DownMbps = fields.field(context, "DownMbps"),
                Ports = fields.field(context, "Ports"),
                HopInterval = fields.field(context, "HopInterval"),
                GroupType = fields.field(context, "GroupType"),
                ChildItems = fields.field(context, "ChildItems"),
                SubChildItems = fields.field(context, "SubChildItems"),
                Filter = fields.field(context, "Filter"),
                MultipleLoad = fields.field(context, "MultipleLoad"),
            )
        }
    }

    class V2rayNTransportExtraShareItemReader : JsonDeserializer<V2rayNTransportExtraShareItem> {
        override fun deserialize(json: JsonElement, typeOfT: Type, context: JsonDeserializationContext): V2rayNTransportExtraShareItem {
            val fields = json.asJsonObject
            return V2rayNTransportExtraShareItem(
                RawHeaderType = fields.field(context, "RawHeaderType"),
                Host = fields.field(context, "Host"),
                Path = fields.field(context, "Path"),
                XhttpMode = fields.field(context, "XhttpMode"),
                XhttpExtra = fields.field(context, "XhttpExtra"),
                GrpcAuthority = fields.field(context, "GrpcAuthority"),
                GrpcServiceName = fields.field(context, "GrpcServiceName"),
                GrpcMode = fields.field(context, "GrpcMode"),
                KcpHeaderType = fields.field(context, "KcpHeaderType"),
                KcpSeed = fields.field(context, "KcpSeed"),
                KcpMtu = fields.field(context, "KcpMtu"),
            )
        }
    }
}
