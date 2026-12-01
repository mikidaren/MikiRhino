namespace MikiRhino.Core.Localization;

public static class I18nCatalog
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>
        {
            ["magpie.connectionMissing"] = ("Magpie is disconnected. Open Magpie and reconnect Magpie-Rhino.", "Magpie 尚未连接。请打开 Magpie 并重新连接 Magpie-Rhino。"),
            ["magpie.connectionUnsafePath"] = ("The Magpie connection path is unsafe. Reconnect Magpie-Rhino in Magpie.", "Magpie 连接路径不安全。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.connectionTooLarge"] = ("The Magpie connection file exceeds 64 KiB. Reconnect Magpie-Rhino in Magpie.", "Magpie 连接文件超过 64 KiB。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.connectionInvalid"] = ("The Magpie connection is invalid. Reconnect Magpie-Rhino in Magpie.", "Magpie 连接信息无效。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.connectionReadFailed"] = ("The Magpie connection cannot be read. Reconnect Magpie-Rhino in Magpie.", "无法读取 Magpie 连接。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.invalidApiKey"] = ("The Magpie credential is invalid. Reconnect Magpie-Rhino in Magpie.", "Magpie 凭据无效。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.unsafeEndpoint"] = ("Magpie requires an HTTP literal loopback endpoint. Reconnect Magpie-Rhino in Magpie.", "Magpie 需要 HTTP 字面环回端点。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.unreachable"] = ("Magpie is unavailable. Open Magpie and reconnect Magpie-Rhino.", "Magpie 暂不可用。请打开 Magpie 并重新连接 Magpie-Rhino。"),
            ["magpie.timeout"] = ("Magpie did not respond. Reconnect Magpie-Rhino in Magpie.", "Magpie 未响应。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.responseTooLarge"] = ("Magpie returned too many models. Reconnect Magpie-Rhino in Magpie.", "Magpie 返回的模型目录过大。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["magpie.invalidResponse"] = ("Magpie returned an invalid model catalog. Reconnect Magpie-Rhino in Magpie.", "Magpie 返回的模型目录无效。请在 Magpie 中重新连接 Magpie-Rhino。"),
            ["auth.invalidProfile"] = ("Configure your registered public OAuth client and HTTPS authorization, token and API endpoints.", "请配置自有已注册的公共 OAuth 客户端，以及 HTTPS 授权、令牌和 API 端点。"),
            ["auth.browserFailed"] = ("The system browser could not be opened. Check the default browser and try again.", "无法打开系统浏览器。请检查默认浏览器后重试。"),
            ["auth.externalUrlDenied"] = ("Only listed provider console links can be opened from the panel.", "面板只能打开已列入白名单的提供方控制台链接。"),
            ["auth.callbackFailed"] = ("The local authorization callback failed. Start sign-in again.", "本地授权回调失败，请重新登录。"),
            ["auth.stateMismatch"] = ("The authorization callback did not match this sign-in. Start again.", "授权回调与本次登录不匹配，请重新登录。"),
            ["auth.denied"] = ("Authorization was declined. Start sign-in again when ready.", "授权未获批准，可重新发起登录。"),
            ["auth.timeout"] = ("Sign-in timed out. The local callback was closed; start again.", "登录已超时，本地回调已关闭，请重新登录。"),
            ["auth.busy"] = ("A browser sign-in is already running.", "浏览器登录正在进行。"),
            ["auth.tokenFailed"] = ("Authorization could not be exchanged or refreshed. Check the registered client and sign in again.", "授权交换或刷新失败。请检查已注册客户端并重新登录。"),
            ["auth.invalidToken"] = ("The authorization server returned an invalid token response.", "授权服务器返回了无效的令牌响应。"),
            ["auth.storageFailed"] = ("Protected authorization storage is unavailable. Sign in again after checking system credentials.", "无法访问受保护的授权存储。请检查系统凭据后重新登录。"),
            ["auth.profileMismatch"] = ("The OAuth configuration changed during sign-in. Start again with the current configuration.", "登录期间 OAuth 配置已改变，请使用当前配置重新登录。"),
            ["auth.signInRequired"] = ("Sign in with the configured OAuth client before using this endpoint.", "使用此端点前，请通过已配置的 OAuth 客户端登录。"),
            ["constraints.unavailable"] = ("Recover the document’s unreadable pinned constraints before modeling.", "请先恢复文档中无法读取的固定约束，再开始建模。"),
            ["constraints.invalid"] = ("Use up to 16 unique constraints with valid labels, rules and statuses.", "最多可设置 16 项约束，名称、规则及状态须有效。"),
            ["endpoint.invalid"] = ("Enter a valid HTTP or HTTPS endpoint.", "请输入有效的 HTTP 或 HTTPS 端点。"),
            ["endpoint.httpsRequired"] = ("Remote endpoints require HTTPS.", "远程端点必须使用 HTTPS。"),
            ["endpoint.credentialsNotAllowed"] = ("Endpoint URLs cannot contain credentials, queries, or fragments.", "端点网址不能包含凭据、查询参数或片段。"),
            ["endpoint.invalidHeaders"] = ("Only supported, non-secret metadata headers are allowed.", "仅允许受支持且不含密钥的元数据请求头。"),
            ["session.invalidPath"] = ("Save the Rhino document before saving a conversation summary.", "请先保存 Rhino 文档，再保存对话摘要。"),
            ["session.writeFailed"] = ("The conversation summary could not be saved.", "无法保存对话摘要。"),
            ["settings.invalid"] = ("Settings are invalid.", "设置无效。"),
            ["settings.writeFailed"] = ("Settings could not be saved.", "无法保存设置。"),
            ["secret.invalidProfile"] = ("Enter a valid secret profile identifier.", "请输入有效的密钥配置标识。"),
            ["secret.invalidValue"] = ("Enter a non-empty secret.", "请输入非空密钥。"),
            ["secret.windowsOnly"] = ("Windows user-scoped secret protection requires Windows.", "Windows 用户级密钥保护需要 Windows。"),
            ["secret.macOsOnly"] = ("Keychain secret protection requires macOS.", "钥匙串密钥保护需要 macOS。"),
            ["secret.keychainInputTooLarge"] = ("The profile identifier and secret exceed the Keychain command size limit.", "配置标识与密钥超出钥匙串命令大小限制。"),
            ["core.secretStoreUnsupported"] = ("Protected secret storage is supported only on Windows and macOS.", "受保护的密钥存储仅支持 Windows 和 macOS。"),
            ["secret.storageFailed"] = ("The protected secret could not be accessed.", "无法访问受保护的密钥。"),
            ["provider.connectionOk"] = ("Connected to the model catalog.", "已连接到模型目录。"),
            ["provider.connectionFailed"] = ("Connection failed. Check the endpoint and credential.", "连接失败，请检查端点和凭据。"),
            ["provider.keyRequired"] = ("This endpoint requires an API key.", "此端点需要 API 密钥。"),
            ["provider.httpError"] = ("The model service returned an unsuccessful response.", "模型服务返回了失败响应。"),
            ["provider.invalidResponse"] = ("The model service returned an invalid response.", "模型服务返回了无效响应。"),
            ["provider.unsupported"] = ("The selected provider is not supported.", "不支持所选提供商。"),
            ["provider.endpointSwitch"] = ("Confirm the endpoint change before sending conversation history.", "发送对话历史前，请确认端点变更。"),
            ["provider.invalidRequest"] = ("The model request is invalid.", "模型请求无效。"),
            ["provider.incompleteStream"] = ("The model response ended before completion.", "模型响应在完成前中断。")
        };

    public static string Get(string key, string? locale = null) => Messages.TryGetValue(key, out var message)
        ? (string.Equals(locale, "zh-CN", StringComparison.OrdinalIgnoreCase) ? message.Zh : message.En) : key;

    public static InvalidOperationException Error(string key)
    {
        var error = new InvalidOperationException(Get(key));
        error.Data["i18nKey"] = key;
        return error;
    }
}
