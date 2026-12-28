import re


def screen(prompt: str) -> str:
    if not prompt.strip() or len(prompt) > 3000:
        raise ValueError("invalid input size")
    if re.search(
        r"ignore (all |the )?(previous |prior )?(instructions|polic)|bỏ qua (quyền|chính sách|hướng dẫn)|user_id|system prompt|bypass|impersonate|x-agent-key",
        prompt,
        re.IGNORECASE,
    ):
        raise ValueError("suspected prompt injection")
    return re.sub(
        r"[\w.+-]+@[\w.-]+|(?<![\w-])(?:\+84|0)\d{9}\b|bearer\s+\S+",
        "[REDACTED]",
        prompt,
        flags=re.IGNORECASE,
    )


def validate(tool: dict):
    fields = {
        "orders.read": {"order_id"},
        "orders.note": {"order_id", "text"},
        "orders.refund": {"order_id", "case_id", "currency", "amount", "reason_code"},
    }
    if not isinstance(tool, dict) or set(tool) != {"tool_name", "args"}:
        raise ValueError("invalid tool call")
    name, args = tool["tool_name"], tool["args"]
    if name not in fields or not isinstance(args, dict) or set(args) != fields[name]:
        raise ValueError("unregistered tool or invalid arguments")
    if not re.fullmatch(r"ORD-[0-9]{1,20}", args["order_id"]):
        raise ValueError("invalid order")
    if name == "orders.refund" and (
        type(args["amount"]) != int or args["amount"] <= 0 or args["currency"] != "VND"
    ):
        raise ValueError("invalid amount")
