namespace MikiRhino.Core.Localization;

public static class I18nCatalog
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>
        {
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
