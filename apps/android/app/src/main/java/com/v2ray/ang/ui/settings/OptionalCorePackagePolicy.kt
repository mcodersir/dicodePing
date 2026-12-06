package com.v2ray.ang.ui.settings

import java.io.File
import java.util.zip.ZipFile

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

    fun archiveIncludesFullCores(file: File, abis: Array<String>): Boolean = ZipFile(file).use { zip ->
        hasFullCores(abis) { (zip.getEntry(it)?.size ?: 0) > 0 }
    }
}

/** Android removes only the requested transfer and its staged output. Do not clear the ID on failure. */
internal fun cancelOptionalDownload(id: Long, remove: (Long) -> Int, clear: () -> Unit) {
    if (id < 0) return
    // A transfer already removed by Android is also safe to forget.
    remove(id)
    clear()
}
