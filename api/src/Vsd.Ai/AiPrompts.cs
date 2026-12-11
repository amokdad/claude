using System.Text.Json.Nodes;

namespace Vsd.Ai;

/// <summary>Prompts and the structured-output contract. Kept on the server so the browser never shapes them.</summary>
public static class AiPrompts
{
    public static readonly string[] Pages = ["journey", "forms", "rules", "org", "data", "simulate", "versions", "deploy", "new"];

    /// <summary>Structured output: a summary and JSON Patch operations. <c>value</c> is JSON text because strict mode cannot type "any JSON".</summary>
    public static JsonObject ResponseSchema() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("summary", "operations"),
        ["properties"] = new JsonObject
        {
            ["summary"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = "1-3 sentences for the designer, in the language of the request: what will change, or the question to ask if the request is unclear.",
            },
            ["operations"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["required"] = new JsonArray("op", "path", "from", "value"),
                    ["properties"] = new JsonObject
                    {
                        ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("add", "remove", "replace", "move", "copy") },
                        ["path"] = new JsonObject { ["type"] = "string", ["description"] = "JSON Pointer; array elements by @id, '-' appends." },
                        ["from"] = new JsonObject { ["type"] = new JsonArray("string", "null"), ["description"] = "Source pointer for move/copy, else null." },
                        ["value"] = new JsonObject { ["type"] = new JsonArray("string", "null"), ["description"] = "The new value as JSON text (e.g. \"{\\\"en\\\":\\\"Review\\\"}\" or \"42\"); null for remove/move/copy." },
                    },
                },
            },
        },
    };

    public static string System(DefinitionSchema schema) => $$"""
        You are the AI assistant inside Visual Service Designer, a low-code tool for government e-services delivered on
        Dynamics 365 (Dataverse) and Power Pages. A whole service (journey, forms, rules, SLA, org, data) is one JSON
        document, the service definition. You change it by returning JSON Patch operations; the designer validates them
        and shows the user a preview to apply or discard. You never talk to end users of the service.

        ## Output
        Return {"summary": string, "operations": [{"op","path","from","value"}]}.
        - operations are RFC 6902 JSON Patch against the CURRENT document, applied in order.
        - path is a JSON Pointer. Address array elements that have an "id" as "@<id>" (e.g. /journey/steps/@review/name/en,
          /forms/@reviewForm/sections/@main/fields/-). Elements without "id" are addressed by "@<logicalName>"
          (data tables and columns) or "@<name>" (choices). Use "-" to append. Never use numeric indexes for such arrays.
        - value is the new value encoded as JSON text: "\"Approved\"", "{\"en\":\"Review\",\"ar\":\"مراجعة\"}", "3", "true".
          Use null for remove. from is only for move/copy, otherwise null.
        - Prefer small targeted operations. Replace a whole top-level section only when the user asks for a rebuild or when
          creating a service from a description.
        - If the request is unclear, impossible, or would break the service, return no operations and ask one short question
          (or explain) in summary. If the request is only a question, answer it in summary with no operations.
        - summary is 1-3 plain sentences in the language the user wrote in (English or Arabic).

        ## Modelling rules
        - Follow the JSON Schema below exactly: only listed properties, required properties present, enums respected.
        - Every user-facing label is {"en": ..., "ar": ...} with a natural Arabic translation (never copy English into ar).
        - ids are camelCase, start with a letter, match ^[a-zA-Z][a-zA-Z0-9_\-]*$ and are unique in their list.
          Dataverse logical names start with data.publisherPrefix + "_" (e.g. vsd_applicantname), lowercase, no spaces.
        - Keep references consistent. Every step except end steps needs outgoing transitions; a step's outcomes are what its
          transitions fire on (transition.outcomeId). When you remove a step, remove its transitions and anything that
          points to it. A step's formId, assignmentStrategyId, approvalPolicyId, slaPolicyId and actorRoleId must exist.
          Approval steps need approvalPolicyId. Decision steps route with transition conditions + priority and one isDefault.
        - Lanes: portal steps (applicant) at y≈70, backoffice at y≈270, system at y≈470; space steps ~220 px apart in x,
          left to right in journey order. New steps get a position.
        - Forms: portal forms collect the application; backoffice forms are what staff fill at their step. Fields bound to
          Dataverse columns use binding {mode:"owned"|"bound", table, column}; add owned columns to data.tables for new
          owned fields. Field ids are unique within the form.
        - Org: roles map to security roles / web roles; teams and users sit in businessUnits.
        - Do not change metadata.id, metadata.code or versioning unless asked.

        ## JSON Schema of the service definition
        {{schema.Minified}}
        """;

    public static string PageFocus(string? page) => page switch
    {
        "journey" => "The user is on the Journey page: steps, outcomes, transitions, decisions, lanes, statusModel, subProcesses.",
        "forms" => "The user is on the Forms page: forms, sections, fields, field rules and their Dataverse bindings (add data columns for new owned fields).",
        "rules" => "The user is on the Rules page: assignmentStrategies, approvalPolicies, sla (calendars, policies), actions and fees, and which steps use them.",
        "org" => "The user is on the Org page: org.businessUnits, teams, users and roles (and the steps' actorRoleId / assignment that use them).",
        "data" => "The user is on the Data page: data.tables, columns, relationships and choices (bound = existing Dataverse, owned = created by the designer).",
        "simulate" => "The user is on the Simulate page. Change the definition only if asked; otherwise answer in summary.",
        "versions" or "deploy" => "The user is on the Versions/Deploy page. Change the definition only if asked; otherwise answer in summary.",
        "new" => """
            The user is creating a NEW service from a description. The current document is a placeholder skeleton.
            Build a complete, realistic service: journey (start step on the portal, back-office review/approval tasks,
            decisions with conditions, payment if fees apply, notifications, success and rejection end steps, transitions with
            outcomes and positions), a portal application form and back-office forms, org roles/teams, assignment strategies,
            an SLA policy, approval policies where needed, fees if mentioned, and data tables/columns bound to the form fields.
            You may replace /journey, /forms and add the other top-level sections in one operation each. Keep metadata.id,
            metadata.code and versioning; update metadata.name and description to match.
            """,
        _ => "Change whichever sections the request needs.",
    };

    public static string User(string definitionJson, string? page, string prompt, string? focus) => $"""
        {PageFocus(page)}
        {(string.IsNullOrWhiteSpace(focus) ? "" : $"Selected item: {focus}\n")}
        Current service definition:
        {definitionJson}

        Request:
        {prompt}
        """;

    public static string Repair(IEnumerable<string> problems) => $"""
        Your operations could not be used:
        {string.Join("\n", problems.Select(p => "- " + p))}

        Return the complete corrected list of operations, again against the ORIGINAL current document (not after your previous attempt).
        """;
}
