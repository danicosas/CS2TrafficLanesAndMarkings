import { useToolHint } from "../hooks/useToolbar";
import { useT } from "../i18n";
import { Message } from "../components/controls";
import { MESSAGES } from "./toolbar";

// The message of the tool with this key (kToolKey in C#), for the tool's own window: the tool
// box, which shows it too, may be closed. Nothing while the tool has none.
export const ToolMessage = ({ tool }: { tool: string }) => {
  const t = useT();
  const hint = useToolHint();
  const message = hint.tool === tool && hint.message ? MESSAGES[hint.message] : undefined;
  return message ? <Message>{t(message)}</Message> : null;
};
