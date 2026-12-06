package com.v2ray.ang.ui.server

import android.view.WindowManager
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringArrayResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import com.v2ray.ang.R
import com.v2ray.ang.core.XDriveTransport
import com.v2ray.ang.extension.toast
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.ui.compose.FormDropdownField
import com.v2ray.ang.ui.compose.FormTextField

class ServerVlessActivity : BaseServerActivity() {

    override val serverConfigType: EConfigType = EConfigType.VLESS

    @Composable
    override fun EditorContent() {
        val commonOptions = rememberFieldOptions()
        val options = commonOptions.copy(networkOptions = commonOptions.networkOptions + XDriveTransport.NETWORK)
        val scope = rememberCoroutineScope()
        val uiState = rememberSaveable(saver = ServerUiState.Saver) {
            ServerUiState.from(
                initialConfig = initialConfig
            )
        }.apply {
            configType = EConfigType.VLESS
        }
        // This draft may contain cloud credentials. Never write it into SavedStateRegistry or a Bundle.
        var privateSettings by remember { mutableStateOf(initialConfig.xdriveSettings.orEmpty()) }
        var showPrivateSettings by remember { mutableStateOf(false) }
        val privateTransport = XDriveTransport.isTransport(uiState.network)
        DisposableEffect(privateTransport) {
            val wasSecure = (window.attributes.flags and WindowManager.LayoutParams.FLAG_SECURE) != 0
            if (privateTransport) window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
            onDispose {
                showPrivateSettings = false
                if (privateTransport && !wasSecure) window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
            }
        }
        val flowOptions = stringArrayResource(R.array.flows).toList()

        ServerEditorScaffold(
            title = serverConfigType.toString(),
            onSaveClick = {
                if (!privateTransport) {
                    saveServer(uiState)
                } else {
                    val settings = XDriveTransport.parseSettings(privateSettings)
                    when {
                        settings == null -> toast(R.string.xdrive_invalid_settings)
                        !XDriveTransport.supportsVlessEncryption(uiState.encryption) -> toast(R.string.xdrive_invalid_encryption)
                        !uiState.streamSecurity.isBlank() && uiState.streamSecurity != "none" && uiState.streamSecurity != "tls" ->
                            toast(R.string.xdrive_invalid_security)
                        uiState.allowInsecure -> toast(R.string.xdrive_invalid_security)
                        uiState.flow.isNotBlank() && uiState.flow != "none" -> toast(R.string.xdrive_invalid_flow)
                        else -> saveServer(uiState, settings.toString())
                    }
                }
            }
        ) {
            CommonBasicFields(uiState)
            VlessProtocolFields(uiState, flowOptions)
            CommonNetworkFields(uiState, options)
            if (privateTransport) {
                Text(stringResource(R.string.xdrive_private_help), style = MaterialTheme.typography.bodyMedium)
                OutlinedTextField(
                    value = privateSettings,
                    onValueChange = { if (it.length <= XDriveTransport.MAX_SETTINGS_LENGTH) privateSettings = it },
                    label = { Text(stringResource(R.string.xdrive_private_settings)) },
                    modifier = Modifier.fillMaxWidth(),
                    minLines = 3,
                    maxLines = 8,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                    visualTransformation = if (showPrivateSettings) VisualTransformation.None else PasswordVisualTransformation(),
                )
                TextButton(onClick = { showPrivateSettings = !showPrivateSettings }) {
                    Text(stringResource(if (showPrivateSettings) R.string.xdrive_hide_settings else R.string.xdrive_show_settings))
                }
            }
            CommonTargetStrategyField(uiState)
            CommonStreamSecurityFields(
                state = uiState,
                options = options,
                scope = scope,
                buildProfileItem = {
                    uiState.toProfileItem(initialConfig).copy(
                        xdriveSettings = if (privateTransport) privateSettings else null,
                    )
                }
            )
        }
    }

    override fun validateProtocolConfig(config: ProfileItem): Boolean {
        if (config.password.isNullOrBlank()) {
            return false
        }
        return true
    }

    @Composable
    private fun VlessProtocolFields(
        state: ServerUiState,
        flowOptions: List<String>
    ) {
        FormTextField(
            label = stringResource(R.string.server_lab_id),
            value = state.password,
            onValueChange = { state.password = it },
            isError = state.isPasswordError
        )
        FormTextField(
            stringResource(R.string.server_lab_encryption),
            state.encryption,
            { state.encryption = it }
        )
        FormDropdownField(
            stringResource(R.string.server_lab_flow),
            state.flow,
            flowOptions,
            { state.flow = it }
        )
    }
}
