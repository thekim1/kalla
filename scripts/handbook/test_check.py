"""Tests for check.py's rule on a link whose text spans a line break (#1394). Standard library only:

    python3 -I -m unittest discover -s scripts/handbook -v
"""

import importlib.util
import sys
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("check", HERE / "check.py")
C = importlib.util.module_from_spec(spec)
sys.modules["check"] = C
spec.loader.exec_module(C)


def errors(text: str, first: int = 1) -> list[str]:
    report = C.Report()
    C.check_split_links("docs/page.md", text.split("\n"), first, report)
    return report.errors


class SplitLinks(unittest.TestCase):
    def test_link_text_across_a_line_break_fails_at_its_first_line(self) -> None:
        found = errors("Intro.\n\nSee [secrets and\ncertificates](secrets-and-certificates.md) for the keys.")
        self.assertEqual(found, ["docs/page.md:3: error: link [secrets and certificates]: its text spans a line break, "
                                 "so Help shows it as raw text; put the text on one line"])

    def test_line_numbers_count_from_first(self) -> None:
        self.assertEqual(len(errors("[a\nb](c.md)", first=10)), 1)
        self.assertTrue(errors("[a\nb](c.md)", first=10)[0].startswith("docs/page.md:10:"))

    def test_text_across_three_lines_and_an_image_and_a_title_fail(self) -> None:
        self.assertEqual(len(errors("[one\ntwo\nthree](x.md)")), 1)
        self.assertEqual(len(errors("![a\npicture](p.png)")), 1)
        self.assertEqual(len(errors('[a\nb](c.md "title")')), 1)

    def test_a_list_item_joins_its_lines_so_its_link_renders(self) -> None:
        # Help joins a list item's lines before reading its links (markdown.ts parseBlocks).
        self.assertEqual(errors("- an item [a\n  b](c.md)"), [])
        self.assertEqual(errors("Intro.\n- an item [a\n  b](c.md)"), [])
        # A paragraph line before the list is read on its own.
        self.assertEqual(len(errors("Text [a\nb](c.md)\n- item")), 1)

    def test_every_split_link_is_named(self) -> None:
        self.assertEqual(len(errors("[a\nb](c.md) and [d\ne](f.md)")), 2)

    def test_links_on_one_line_pass(self) -> None:
        self.assertEqual(errors("See [secrets and certificates](secrets-and-certificates.md)\nand [b](c.md#d)."), [])

    def test_a_blank_line_ends_the_text_a_link_can_span(self) -> None:
        self.assertEqual(errors("[a\n\nb](c.md)"), [])

    def test_code_is_left_out(self) -> None:
        self.assertEqual(errors("```\n[a\nb](c.md)\n```"), [])
        self.assertEqual(errors("`[a`\n`b](c.md)`"), [])
        self.assertEqual(errors("Text\n```bash\necho [a\n```\nb](c.md)"), [])
        self.assertEqual(errors("~~~\n[a\nb](c.md)\n~~~"), [])

    def test_brackets_that_are_not_a_link_pass(self) -> None:
        self.assertEqual(errors("[a\nb]: c.md"), [])           # a reference definition
        self.assertEqual(errors("[a\nb] (c.md)"), [])          # a space before the target
        self.assertEqual(errors("an array [1,\n2] and (x)"), [])
        self.assertEqual(errors("\\[a\nb](c.md)"), [])         # an escaped bracket
        self.assertEqual(errors("[a\nb](c d)"), [])            # a target with a space


if __name__ == "__main__":
    unittest.main()
