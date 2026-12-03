- **The agent loop makes tool steps at ordinary model prices** (#1291, #1299): the cost reserve is a floor of 2,000
  output tokens for the final answer instead of its full length, a tool step runs while the cost limit still buys it
  256 tokens after that floor, and every step's `max_tokens` is what the limit leaves, at most the answer length (no
  fixed 1,024 for an intermediate step). Before, an assistant using tools on a model at $10–15 per million output went
  straight to its final step under the $0.05 default and never called a tool (tools design §6.5, §6.9).
