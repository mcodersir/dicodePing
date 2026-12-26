package com.v2ray.ang.core

import com.google.gson.JsonParser
import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.V2rayConfig.OutboundBean
import com.v2ray.ang.util.JsonUtil
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class GeneratedXraySchemaTest {
    private fun outbound(protocol: String = "vless", network: String = "tcp", flow: String? = null) = OutboundBean(
        protocol = protocol, settings = OutboundBean.OutSettingsBean(flow = flow), streamSettings = OutboundBean.StreamSettingsBean(network = network),
    )
    @Test fun multiplexIsNestedAndVisionHasOnlyUdpPool() {
        val row = outbound("vmess")
        row.settings?.multiplex = CoreOutboundBuilder.buildMultiplex(row, true, 16, 8, "reject")
        val json = JsonParser.parseString(JsonUtil.toJson(row)).asJsonObject
        assertFalse(json.has("mux"))
        val mux = json.getAsJsonObject("settings").getAsJsonObject("multiplex")
        assertEquals(16, mux.get("maxInnerConns").asInt)
        assertEquals(8, mux.get("xudpMaxInnerConns").asInt)
        val vision = CoreOutboundBuilder.buildMultiplex(outbound(flow = "xtls-rprx-vision"), true, 8, 4, "allow")
        assertNull(vision?.maxInnerConns)
        assertEquals(4, vision?.xudpMaxInnerConns)
        assertNull(CoreOutboundBuilder.buildMultiplex(outbound(network = "xhttp"), true, 8, 8, "reject"))
        assertNull(CoreOutboundBuilder.buildMultiplex(outbound("socks"), true, 8, 8, "reject"))
        assertNull(CoreOutboundBuilder.buildMultiplex(outbound(), false, 8, 8, "reject"))
    }
    @Test fun multiplexRejectsValuesOutsideNativeSigned16BitRange() {
        val valid = CoreOutboundBuilder.buildMultiplex(outbound(), true, 32767, 32767, "reject")
        assertEquals(32767, valid?.maxInnerConns)
        assertEquals(32767, valid?.xudpMaxInnerConns)
        val invalid = CoreOutboundBuilder.buildMultiplex(outbound(), true, 32768, Int.MAX_VALUE, "allow")
        assertEquals(8, invalid?.maxInnerConns)
        assertEquals(AppConfig.DEFAULT_MUX_XUDP_CONCURRENCY.toInt(), invalid?.xudpMaxInnerConns)
        assertEquals("allow", invalid?.xudpProxyUDP443)
        assertNull(CoreOutboundBuilder.buildMultiplex(outbound(), true, -1, -1, "reject"))
    }
    @Test fun blockIsUnconditionalAndNotConfusedWithDirectRoute() {
        val row = GeneratedXrayBlock.create()
        assertEquals(AppConfig.TAG_BLOCKED, row.tag)
        assertTrue(GeneratedXrayBlock.isBlock(row))
        val json = JsonParser.parseString(JsonUtil.toJson(row)).asJsonObject
        assertTrue(GeneratedXrayBlock.isBlock(json))
        assertEquals(0, json.getAsJsonObject("settings").getAsJsonArray("firewall")[0].asJsonObject.get("delay").asInt)
        assertFalse(GeneratedXrayBlock.isBlock(JsonParser.parseString("""{"protocol":"freedom"}""").asJsonObject))
        assertFalse(GeneratedXrayBlock.isBlock(JsonParser.parseString("""{"protocol":"freedom","settings":{"firewall":[{"action":"block","port":443}]}}""").asJsonObject))
        assertTrue(GeneratedXrayBlock.isBlock(JsonParser.parseString("""{"protocol":"blackhole"}""").asJsonObject))
    }
    @Test fun generatedBridgeUsesRecognizableBlockAndAdblockStillApplies() {
        val bridge = SingBoxConfig.xrayBridge(7878, 10808)
        val block = bridge.getAsJsonArray("outbounds").last().asJsonObject
        assertTrue(GeneratedXrayBlock.isBlock(block))
        assertTrue(ConnectionAdBlock.applyToManagedBridge(bridge, true, ConnectionAdBlock.ProfilePath.ManagedFox, AppConfig.TAG_BLOCKED).isNotEmpty())
    }
}
