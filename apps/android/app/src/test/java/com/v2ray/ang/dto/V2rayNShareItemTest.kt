package com.v2ray.ang.dto

import com.google.gson.Gson
import com.v2ray.ang.enums.EConfigType
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

/** Unit tests for V2rayNShareItem, the profile JSON that v2rayN and PattN share. */
class V2rayNShareItemTest {

    @Test
    fun toProfileItem_readsTheEchOutboundThatPattNShares() {
        // PattN shares ProfileItem.EchOutbound under this name, next to EchConfigList.
        val echOutbound = """{"tag": "ech-out", "protocol": "freedom"}"""
        val item = Gson().fromJson(
            """
            {
              "ConfigType": 5, "Address": "example.com", "Port": 443, "Network": "raw", "StreamSecurity": "tls",
              "EchConfigList": "cloudflare-ech.com+https://1.1.1.1/dns-query",
              "EchOutbound": ${Gson().toJson(echOutbound)}
            }
            """,
            V2rayNShareItem::class.java,
        )

        val profile = item.toProfileItem()

        assertEquals(EConfigType.VLESS, profile.configType)
        assertEquals("cloudflare-ech.com+https://1.1.1.1/dns-query", profile.echConfigList)
        assertEquals(echOutbound, profile.echOutbound)
    }

    @Test
    fun keepsMissingNullAndNestedFieldsCompatible() {
        val gson = Gson()
        val item = gson.fromJson(
            """{"ConfigType":"5","Port":"443","Subid":null,"UnknownFutureValue":true,
                "ProtoExtraObj":{"Flow":"xtls-rprx-vision","DownMbps":"20"},
                "TransportExtraObj":{"Path":"/test","Host":null}}""",
            V2rayNShareItem::class.java,
        )

        assertEquals(5, item.ConfigType)
        assertEquals(443, item.Port)
        assertNull(item.Subid)
        assertNull(item.Remarks)
        assertEquals("xtls-rprx-vision", item.ProtoExtraObj?.Flow)
        assertEquals(20, item.ProtoExtraObj?.DownMbps)
        assertEquals("/test", item.TransportExtraObj?.Path)
        assertNull(item.TransportExtraObj?.Host)
        assertEquals(item, gson.fromJson(gson.toJson(item), V2rayNShareItem::class.java))
    }
    @Test
    fun policyStrategyUsesAppValueButOrdinaryProfilesRetainIdentity() {
        val gson = Gson()
        for ((load, stored, old) in listOf(Triple(2,"2","random"), Triple(3,"3","roundRobin"), Triple(4,"1","leastLoad"))) {
            val group = gson.fromJson("""{"ConfigType":101,"ProtoExtraObj":{"MultipleLoad":$load}}""", V2rayNShareItem::class.java)
            val ordinary = gson.fromJson("""{"ConfigType":5,"ProtoExtraObj":{"MultipleLoad":$load}}""", V2rayNShareItem::class.java)
            assertEquals(stored, group.toProfileItem().policyGroupType)
            assertEquals(old, ordinary.toProfileItem().policyGroupType)
        }
    }
}
