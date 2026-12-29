"""Tests of the OpenAPI checks that need no oasdiff; CI's self-test step covers oasdiff itself."""

import copy
import unittest

import check_openapi

PROBLEM = {"description": "Failed.", "content": {"application/problem+json": {"schema": {"type": "object"}}}}
DOCUMENT = {
    "paths": {
        "/web/things/{thingId}": {
            "post": {
                "operationId": "changeThing",
                "summary": "Change a thing",
                "description": "Changes it.",
                "tags": ["Things"],
                "security": [],
                "parameters": [{"name": "thingId", "description": "The thing.", "schema": {"type": "string"}}],
                "requestBody": {
                    "description": "The request.",
                    "content": {"application/json": {"schema": {"$ref": "#/components/schemas/Change"}}},
                },
                "responses": {
                    "200": {
                        "description": "Succeeded.",
                        "content": {"application/json": {"schema": {"$ref": "#/components/schemas/Changed"}}},
                    },
                    "429": PROBLEM,
                    "500": PROBLEM,
                },
            }
        }
    },
    "components": {
        "schemas": {
            "Change": {"type": "object", "properties": {"name": {"type": "string"}}},
            "Changed": {"type": "object", "required": ["id"], "properties": {"id": {"type": "string"}}},
        }
    },
}


class CompletenessTests(unittest.TestCase):
    def operation(self, document):
        return document["paths"]["/web/things/{thingId}"]["post"]

    def test_a_documented_operation_passes(self):
        self.assertEqual([], check_openapi.missing_documentation(DOCUMENT))

    def test_an_empty_document_fails(self):
        self.assertIn("no operations", check_openapi.missing_documentation({"paths": {}})[0])

    def test_each_gap_is_named_with_its_operation(self):
        gaps = {
            "no operationId": lambda o: o.pop("operationId"),
            "no summary": lambda o: o.pop("summary"),
            "no description": lambda o: o.pop("description"),
            "no tags": lambda o: o.pop("tags"),
            "sign-in": lambda o: o.pop("security"),
            "parameter 'thingId'": lambda o: o["parameters"][0].pop("description"),
            "request body": lambda o: o["requestBody"].pop("content"),
            "no success response": lambda o: o["responses"].pop("200"),
            "response 200 has no schema": lambda o: o["responses"]["200"].pop("content"),
            "no 429 response": lambda o: o["responses"].pop("429"),
            "not Problem Details": lambda o: o["responses"].update({"500": {"description": "Failed."}}),
        }
        for expected, damage in gaps.items():
            with self.subTest(expected):
                document = copy.deepcopy(DOCUMENT)
                damage(self.operation(document))
                problems = check_openapi.missing_documentation(document)
                self.assertTrue(problems)
                self.assertIn("POST /web/things/{thingId}: ", problems[0])
                self.assertIn(expected, " ".join(problems))

    def test_a_repeated_operation_id_fails(self):
        document = copy.deepcopy(DOCUMENT)
        document["paths"]["/web/other"] = {"post": copy.deepcopy(self.operation(document))}
        self.assertIn("is also used by", " ".join(check_openapi.missing_documentation(document)))


class BreakingCopyTests(unittest.TestCase):
    def test_each_copy_differs_and_the_original_is_untouched(self):
        original = copy.deepcopy(DOCUMENT)
        copies = [broken for _, broken in check_openapi.breaking_copies(DOCUMENT)]
        self.assertEqual(3, len(copies))
        self.assertTrue(all(broken != original for broken in copies))
        self.assertEqual(original, DOCUMENT)
        self.assertNotIn("id", copies[1]["components"]["schemas"]["Changed"]["properties"])
        self.assertIn("deliberatelyBreaking", copies[2]["components"]["schemas"]["Change"]["required"])


class BreakingCopyRefusalTests(unittest.TestCase):
    def refusal(self, change):
        document = copy.deepcopy(DOCUMENT)
        change(document)
        with self.assertRaises(SystemExit) as raised:
            list(check_openapi.breaking_copies(document))
        return str(raised.exception)

    def test_no_paths_says_to_regenerate(self):
        message = self.refusal(lambda d: d["paths"].clear())
        self.assertIn("has no paths", message)
        self.assertIn("Regenerate the document and run this check again", message)

    def test_no_required_response_member_says_to_check_the_response_schemas(self):
        message = self.refusal(lambda d: d["components"]["schemas"]["Changed"].pop("required"))
        self.assertIn("No success response has a required member", message)
        self.assertIn("Check the response schemas", message)

    def test_no_request_properties_says_to_check_the_request_schemas(self):
        message = self.refusal(lambda d: d["components"]["schemas"]["Change"].pop("properties"))
        self.assertIn("No request body has properties", message)
        self.assertIn("Check the request schemas", message)


if __name__ == "__main__":
    unittest.main()
