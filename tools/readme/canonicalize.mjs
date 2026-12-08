// Transport the C# producer's virtual README through the public package API.
import {
  executeQualityRequest,
  validateQualityResult,
} from "@hadden-industries/markdown-quality";

async function runLogicalOperation(root, mode, document) {
  const result = await executeQualityRequest({ root, mode, document });
  const expected = { operation: mode, dryRun: false };
  // An operational failure before admission has no document to correlate.
  if (result.exitCode !== 2 || result.document !== null) {
    expected.documentPath = document.path;
    expected.requestId = document.requestId;
  }
  validateQualityResult(result, expected);
  if (
    result.writtenPaths.length !== 0 ||
    (result.exitCode === 0 && result.operationStatus !== "completed")
  ) {
    throw new Error("Unexpected Markdown operation status or write effects.");
  }
  return result;
}

function reportFailure(result) {
  const issue =
    result.errors[0]?.code ??
    result.diagnostics.find((item) => item.severity === "error")?.rule ??
    result.diagnostics[0]?.rule;
  process.stderr.write(
    `README ${result.operation} failed.${issue ? ` Reported issue ${issue}.` : ""}\n`,
  );
  process.exitCode = result.exitCode;
}

async function canonicalize() {
  const root = process.argv[2];
  const chunks = [];
  let bytes = 0;
  for await (const chunk of process.stdin) {
    bytes += chunk.length;
    if (bytes > 8_388_608)
      throw new Error("README request exceeds its transport limit.");
    chunks.push(chunk);
  }
  const document = JSON.parse(
    new TextDecoder("utf-8", { fatal: true }).decode(Buffer.concat(chunks)),
  );
  if (typeof document?.requestId !== "string" || document.requestId === "") {
    throw new Error("README request requires a request ID.");
  }

  const formatted = await runLogicalOperation(root, "format", document);
  if (formatted.exitCode !== 0) {
    reportFailure(formatted);
    return;
  }

  // Check the exact formatted bytes before allowing guarded replacement in C#.
  const candidate = {
    path: document.path,
    requestId: document.requestId,
    contentBase64: formatted.document.contentBase64,
  };
  const checked = await runLogicalOperation(root, "check", candidate);
  if (checked.exitCode !== 0) {
    reportFailure(checked);
    return;
  }
  if (checked.document.contentBase64 !== candidate.contentBase64) {
    throw new Error("Markdown check returned different README bytes.");
  }

  // This response belongs to the bridge. The package's report stays in Node.
  process.stdout.write(
    JSON.stringify({ protocolVersion: 1, ...candidate }) + "\n",
  );
}

try {
  await canonicalize();
} catch (error) {
  process.stderr.write(
    `README bridge failed (${error.code ?? "README_DOCUMENT_FAILED"}).\n`,
  );
  process.exitCode = 2;
}
