"""Synthesise one line with edge-tts and record the time of every spoken word.

The edge-tts command line only reports sentence boundaries, so filmaker runs this small script with the
Python interpreter that has edge-tts installed. Output: the MP3 plus a JSON file
{"words": [{"text": str, "offset": int, "duration": int}]} with times in 100 ns units.
"""

import argparse
import asyncio
import json

import edge_tts


async def synthesise(args: argparse.Namespace) -> None:
    with open(args.file, encoding="utf-8") as handle:
        text = handle.read()

    options = {"rate": args.rate, "boundary": "WordBoundary"}
    if args.pitch:
        options["pitch"] = args.pitch
    if args.volume:
        options["volume"] = args.volume

    words = []
    communicate = edge_tts.Communicate(text, args.voice, **options)
    with open(args.write_media, "wb") as audio:
        async for chunk in communicate.stream():
            if chunk["type"] == "audio":
                audio.write(chunk["data"])
            elif chunk["type"] == "WordBoundary":
                words.append({"text": chunk["text"], "offset": chunk["offset"], "duration": chunk["duration"]})

    with open(args.write_words, "w", encoding="utf-8") as handle:
        json.dump({"words": words}, handle, ensure_ascii=False)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--file", required=True)
    parser.add_argument("--voice", required=True)
    parser.add_argument("--rate", default="+0%")
    parser.add_argument("--pitch")
    parser.add_argument("--volume")
    parser.add_argument("--write-media", required=True)
    parser.add_argument("--write-words", required=True)
    asyncio.run(synthesise(parser.parse_args()))


if __name__ == "__main__":
    main()
