use harper_core::{
    linting::{LintGroup, Linter, Suggestion},
    spell::FstDictionary,
    Dialect, Document,
};
use serde_json::json;
use std::io::{self, BufRead, Write};

fn main() -> io::Result<()> {
    std::panic::set_hook(Box::new(|_| {}));
    let mut rules = LintGroup::new_curated(FstDictionary::curated(), Dialect::American);
    let mut out = io::stdout().lock();
    for line in io::stdin().lock().lines().take(2048) {
        let input: String = serde_json::from_str(&line?).map_err(|_| io::ErrorKind::InvalidData)?;
        if input.len() > 12000 {
            break;
        }
        let doc = Document::new_plain_english_curated(&input);
        let chars = doc.get_source();
        let mut offsets = vec![0];
        for c in chars {
            offsets.push(offsets.last().unwrap() + c.len_utf16());
        }
        let mut result = Vec::new();
        for item in rules.lint(&doc) {
            let kind = format!("{:?}", item.lint_kind);
            let a = item.span.start;
            let b = item.span.end;
            if kind == "Spelling" || b > chars.len() || b <= a {
                continue;
            }
            let fixes: Vec<String> = item
                .suggestions
                .iter()
                .take(9)
                .map(|s| match s {
                    Suggestion::Remove => String::new(),
                    Suggestion::InsertAfter(x) => chars[a..b].iter().chain(x.iter()).collect(),
                    Suggestion::ReplaceWith(x) => x.iter().collect(),
                })
                .collect();
            result.push(json!([offsets[a], offsets[b], kind, item.message, fixes]));
            if result.len() >= 48 {
                break;
            }
        }
        writeln!(out, "{}", json!(result))?;
        out.flush()?;
    }
    Ok(())
}
