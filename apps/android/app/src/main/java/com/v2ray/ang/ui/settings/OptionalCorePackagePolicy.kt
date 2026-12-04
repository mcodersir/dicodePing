package com.v2ray.ang.ui.settings

private val fullCoreFiles = listOf("libsingbox.so", "libaether.so")

internal object OptionalCorePackagePolicy {
    fun compatible(
        installedPackage: String,
        candidatePackage: String,
        installedCode: Long,
        candidateCode: Long,
        installedVersion: String,
        candidateVersion: String?,
        installedSigners: Set<String>,
        candidateSigners: Set<String>,
    ): Boolean = installedPackage == "ir.dicode.ping.fdroid" && candidatePackage == installedPackage &&
        candidateCode == installedCode && candidateVersion == installedVersion &&
        installedSigners.isNotEmpty() && installedSigners == candidateSigners

    fun hasFullCores(abis: Array<String>, entryExists: (String) -> Boolean): Boolean =
        abis.any { abi -> fullCoreFiles.all { name -> entryExists("lib/$abi/$name") } }
}
