package com.v2ray.ang.core

import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.entities.RulesetItem
import com.v2ray.ang.enums.BalancerStrategyType
import com.v2ray.ang.dto.UrlContentRequest
import com.v2ray.ang.util.HttpUtil
import com.v2ray.ang.util.Utils
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class PattngConnectionRegressionTest {
    private val direct = RulesetItem(domain = listOf("domain:example.org"), process = listOf("app.one", "app.two"), outboundTag = AppConfig.TAG_DIRECT)
    @Test fun appSpecificRulesNeverBecomeGlobal() {
        assertFalse(direct.appliesToAllApps)
        assertFalse(direct.copy(process = null, enabled = false).appliesToAllApps)
        assertTrue(direct.copy(process = null).appliesToAllApps)
        assertNull(CoreConfigManager.buildUserRule(direct) { emptyList() })
        val rule = requireNotNull(CoreConfigManager.buildUserRule(direct) { listOf("12345") })
        assertEquals(listOf("12345"), rule.process)
        assertEquals(direct.domain, rule.domain)
        assertEquals(direct.outboundTag, rule.outboundTag)
        assertEquals(direct.domain, CoreConfigManager.buildUserRule(direct.copy(process = null)) { error("not scoped") }?.domain)
    }
    @Test fun previouslyImportedStrategiesResolveCorrectly() {
        for (strategy in BalancerStrategyType.entries) {
            assertEquals(strategy, BalancerStrategyType.from(strategy.policyGroupType))
            assertEquals(strategy, BalancerStrategyType.from(strategy.policyGroupTypeValue))
        }
    }
    @Test fun malformedDownloadUrlsAreRefused() {
        listOf("https://", "http://example.org:99999", "file:///private").forEach {
            assertNull(HttpUtil.getUrlContent(UrlContentRequest(it)))
        }
    }
}
