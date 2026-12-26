package com.v2ray.ang.core

import com.google.gson.JsonObject
import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.V2rayConfig.OutboundBean

/** Own only an unconditional block outbound, never a generic direct freedom route. */
internal object GeneratedXrayBlock {
    fun create(): OutboundBean = OutboundBean(
        protocol = "freedom", tag = AppConfig.TAG_BLOCKED,
        settings = OutboundBean.OutSettingsBean(firewall = listOf(OutboundBean.OutSettingsBean.FreedomFirewallBean("block", 0))),
    )
    fun isBlock(row: OutboundBean): Boolean = row.protocol == "blackhole" ||
        (row.protocol == "freedom" && row.settings?.firewall?.singleOrNull()?.action == "block")
    fun isBlock(row: JsonObject): Boolean = runCatching {
        if (row.get("protocol")?.asString == "blackhole") return true
        if (row.get("protocol")?.asString != "freedom") return false
        val firewall = row.getAsJsonObject("settings")?.getAsJsonArray("firewall") ?: return false
        if (firewall.size() != 1) return false
        val rule = firewall[0].asJsonObject
        rule.get("action")?.asString == "block" && rule.keySet().all { it == "action" || it == "delay" }
    }.getOrDefault(false)
}
