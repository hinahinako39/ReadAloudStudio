"""One offline text request per worker, so closing the coach releases its memory."""
import json
import os
import sys
from pathlib import Path

os.environ["HF_HUB_OFFLINE"] = "1"
os.environ["TRANSFORMERS_OFFLINE"] = "1"
os.environ["TOKENIZERS_PARALLELISM"] = "false"


def generate(model_dir, request):
    import torch
    from transformers import AutoModelForCausalLM, AutoTokenizer, GenerationConfig

    torch.set_num_threads(min(6, os.cpu_count() or 1))
    tokenizer = AutoTokenizer.from_pretrained(model_dir, local_files_only=True)
    messages = [{"role": "system", "content": request["instruction"]}, {"role": "user", "content": request["input"]}]
    tokens = tokenizer.apply_chat_template(messages, tokenize=True, add_generation_prompt=True, return_tensors="pt")

    def run(device):
        model = AutoModelForCausalLM.from_pretrained(model_dir, local_files_only=True, use_safetensors=True,
                                                     dtype=torch.float16 if device == "cuda" else torch.float32)
        model.to(device).eval()
        config = GenerationConfig(do_sample=False, max_new_tokens=request["maxTokens"],
                                  eos_token_id=model.generation_config.eos_token_id, pad_token_id=tokenizer.eos_token_id)
        with torch.inference_mode():
            input_ids = tokens.to(device)
            result = model.generate(input_ids, attention_mask=torch.ones_like(input_ids), generation_config=config)
        return tokenizer.decode(result[0, tokens.shape[1]:], skip_special_tokens=True).strip()

    if torch.cuda.is_available():
        try:
            if torch.cuda.mem_get_info()[0] >= 4 * 1024**3:
                return run("cuda")
        except torch.cuda.OutOfMemoryError:
            torch.cuda.empty_cache()
        except RuntimeError:
            # A driver or memory change can invalidate the initial device check.
            pass
    return run("cpu")


if __name__ == "__main__":
    request = json.load(sys.stdin)
    answer = generate(Path(sys.argv[1]), request)
    print(json.dumps({"answer": answer}, ensure_ascii=False))
