namespace CrossSort;

// Public connection details only. The name is derived from the endpoint, so an
// update to a preset never silently changes the destination of a saved key.
internal sealed record AdvisorProvider(string Name,string BaseUrl,string[] Models,string Help,
    string Website="",string? ListUrl=null)
{
    internal const string Go="https://opencode.ai/inference/go/openai/v1";
    internal const string Console="https://opencode.ai/inference/openai/v1";
    internal static readonly AdvisorProvider[] All=
    [
        new("DeepSeek 官方","https://api.deepseek.com/v1",["deepseek-flash","deepseek-v4-pro"],
            "使用 DeepSeek 开放平台的 API 密钥。","https://platform.deepseek.com/api_keys"),
        new("OpenCode · Zen / Console",Console,["glm-5.3","qwen3.8-flash","deepseek-v4-pro"],
            "使用 OpenCode 工作区的 API 密钥。客户端专用的免费模型不可用。","https://opencode.ai/auth",
            "https://opencode.ai/inference/v1/models"),
        new("OpenCode Go",Go,["glm-5.3-flash","glm-5.3","qwen3.8-flash"],
            "Go 订阅面向编程助手，可能限制此类请求。请核对账户权限。","https://opencode.ai/docs/console/go/",
            "https://opencode.ai/inference/go/v1/models"),
        new("Kimi · 国内","https://api.moonshot.cn/v1",["kimi-k3.1-pro"],
            "使用月之暗面国内开放平台的密钥。","https://platform.moonshot.cn/console/api-keys"),
        new("智谱 GLM","https://open.bigmodel.cn/api/paas/v4",["glm-5.4","glm-5.3-flash"],
            "使用智谱开放平台通用接口。","https://open.bigmodel.cn/usercenter/proj-mgmt/apikeys"),
        new("通义千问 · 百炼","https://dashscope.aliyuncs.com/compatible-mode/v1",["qwen-plus","qwen-flash"],
            "北京公共地址。若使用专属工作空间，请改填控制台提供的兼容地址。","https://bailian.console.aliyun.com/"),
        new("硅基流动 · 国内","https://api.siliconflow.cn/v1",["deepseek-ai/DeepSeek-V4-Flash"],
            "模型 ID 需包含提供方前缀。","https://cloud.siliconflow.cn/account/ak"),
        new("OpenRouter","https://openrouter.ai/api/v1",["deepseek/deepseek-v4-flash","openai/gpt-4.1-mini"],
            "模型 ID 需包含提供方前缀。","https://openrouter.ai/settings/keys"),
        new("OpenAI 官方","https://api.openai.com/v1",["gpt-4.1-mini","gpt-4.1-nano"],
            "请选择支持 Chat Completions 的文本模型。","https://platform.openai.com/api-keys"),
        new("Magpie · 本机网关","http://127.0.0.1:3425/v1",[],
            "请先启动 Magpie，按网关配置填写密钥并获取模型。请求可能由网关转发到云端。"),
        new("Ollama · 本机","http://localhost:11434/v1",[],
            "请先启动 Ollama 并下载模型，然后点「获取模型」。"),
        new("LM Studio · 本机","http://localhost:1234/v1",[],
            "请先启动本地服务器，然后点「获取模型」。")
    ];
    internal static AdvisorProvider? Find(string endpoint)=>All.FirstOrDefault(p=>
        endpoint.Trim().TrimEnd('/')==p.BaseUrl || endpoint==p.BaseUrl+"/chat/completions");
    internal static string ModelsAddress(string url)
    {
        var chat=AdvisorSettings.Address(url);
        return Find(chat)?.ListUrl??chat[..^"/chat/completions".Length]+"/models";
    }
}
