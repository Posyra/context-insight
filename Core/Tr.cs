namespace Posyra.ContextInsight.Core;

/// <summary>Inline bilingual text. The mod entry keeps <see cref="Chinese"/> in step with the host language.</summary>
internal static class Tr
{
    public static volatile bool Chinese = true;
    public static string Of(string zh, string en) => Chinese ? zh : en;

    public static string Name(Cat c) => c switch
    {
        Cat.System => Of("系统提示词", "System prompt"), Cat.Tools => Of("工具定义", "Tool schemas"),
        Cat.User => Of("用户消息", "User messages"), Cat.Injected => Of("注入上下文", "Injected context"),
        Cat.Skills => Of("技能注入", "Skill injections"), Cat.Reasoning => Of("模型思考", "Reasoning"),
        Cat.Answer => Of("模型回复", "Answers"), Cat.ToolCalls => Of("工具调用", "Tool calls"),
        Cat.ToolResults => Of("工具结果", "Tool results"), Cat.Media => Of("图像内容", "Image input"),
        Cat.Attachments => Of("附件与引用", "Attachments"), Cat.Summary => Of("压缩摘要", "Summaries"),
        Cat.Reminders => Of("运行时提醒", "Reminders"), Cat.AgentResults => Of("子代理回报", "Agent reports"),
        Cat.Residual => Of("请求差额", "Request difference"), Cat.Auxiliary => Of("其他请求", "Other requests"), _ => c.ToString()
    };

    public static string Name(EventKind k) => k switch
    {
        EventKind.Compaction => Of("压缩", "Compact"), EventKind.CompactionFailed => Of("压缩失败", "Compact failed"),
        EventKind.Prune => Of("剪枝", "Prune"), EventKind.Inject => Of("注入", "Inject"), EventKind.SkillLoad => Of("技能", "Skill"),
        EventKind.ModelSwitch => Of("切换模型", "Model switch"), EventKind.Subagent => Of("子代理", "Subagent"),
        EventKind.Steer => Of("插话", "Steer"), EventKind.BackgroundJob => Of("后台任务", "Background job"),
        EventKind.Error => Of("错误", "Error"), _ => Of("已停止", "Stopped")
    };
}