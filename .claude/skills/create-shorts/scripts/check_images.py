"""Check montage frames and covers against the preceding ten Shorts."""

import argparse
from dataclasses import dataclass
import json
from pathlib import Path
import sys


REPO = Path(__file__).resolve().parents[4]
WINDOW = 10
MAX_HASH_DISTANCE = 5


@dataclass(frozen=True)
class Image:
    label: str | None = None
    sha256: str | None = None
    source: str | None = None
    perceptual_hash: str | None = None
    difference_hash: str | None = None

    @property
    def name(self):
        return self.label or self.sha256 or self.source or 'неопознанное изображение'


def load_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def close_hash(left, right):
    if not left or not right or len(left) != len(right):
        return False
    return (int(left, 16) ^ int(right, 16)).bit_count() <= MAX_HASH_DISTANCE


def same_image(left, right):
    for first, second in (
        (left.label, right.label),
        (left.sha256, right.sha256),
        (left.source, right.source),
    ):
        if first and first == second:
            return True

    return close_hash(left.perceptual_hash, right.perceptual_hash) and close_hash(
        left.difference_hash, right.difference_hash
    )


def catalog_index(catalog):
    catalog_images = [
        Image(
            item.get("selectionLabel"),
            item.get("sha256"),
            item.get("sourceImageUrl"),
            item.get("perceptualHash"),
            item.get("differenceHash"),
        )
        for item in catalog["accepted"]
    ]
    by_label = {item.label: item for item in catalog_images if item.label}
    by_sha = {item.sha256: item for item in catalog_images if item.sha256}
    return catalog_images, by_label, by_sha


def resolve_image(reference, by_label, by_sha):
    if isinstance(reference, str):
        return by_label.get(reference, Image(label=reference))

    label = reference.get("label")
    digest = reference.get("sourceSha256") or reference.get("sha256")
    return by_sha.get(digest) or by_label.get(label) or Image(label, digest, reference.get("sourceImageUrl"))


def release_images(release, by_label, by_sha):
    video = release.get("video") or {}
    references = list(video.get("images") or [])
    cover = video.get("thumbnailDraft") or video.get("thumbnail")
    if isinstance(cover, dict):
        references.append(cover)
    return [resolve_image(reference, by_label, by_sha) for reference in references]


def publication_order(release):
    publication = release["publication"]
    return (
        publication.get("publishedAt") or publication.get("scheduledAt") or publication.get("publishedDate") or "",
        release["id"],
    )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--registry", type=Path, default=REPO / "docs/shorts/registry.json")
    parser.add_argument("--catalog", type=Path, default=REPO / "docs/image-catalog.json")
    parser.add_argument("--available", action="store_true", help="List catalogue images clear of recent Shorts")
    parser.add_argument("plans", type=Path, nargs="*", help="Edit JSON files in intended publication order")
    args = parser.parse_args()
    if not args.available and not args.plans:
        parser.error("pass at least one plan or --available")

    catalog_images, by_label, by_sha = catalog_index(load_json(args.catalog))
    registry = load_json(args.registry)
    history = [
        (release["id"], release_images(release, by_label, by_sha))
        for release in sorted(
            (release for release in registry["shorts"] if release.get("publication")),
            key=publication_order,
        )
    ]
    collisions = []
    for path in args.plans:
        plan = load_json(path)
        plan_id = plan.get("id", path.stem)
        shots = plan.get("shots") or []
        cover = plan.get("cover")
        references = [("кадр", shot) for shot in shots]
        if cover:
            references.append(("обложка", cover))
        if not shots:
            collisions.append(f"{plan_id}: в монтажном плане нет кадров")

        used = []
        for kind, reference in references:
            image = resolve_image(reference, by_label, by_sha)
            if not image.sha256:
                collisions.append(f"{plan_id}: {kind} {image.name} отсутствует в каталоге")
                continue

            for prior_id, images in history[-WINDOW:]:
                previous = next((other for other in images if same_image(image, other)), None)
                if previous:
                    collisions.append(f"{plan_id}: {kind} {image.name} повторяет {previous.name} из {prior_id}")
            if kind == "кадр" and any(same_image(image, other) for other in used):
                collisions.append(f"{plan_id}: кадр {image.name} повторяется внутри ролика")
            used.append(image)
        history.append((plan_id, used))

    for collision in collisions:
        print(collision, file=sys.stderr)
    if collisions:
        return 1

    if args.available:
        recent = [item for _, images in history[-WINDOW:] for item in images]
        for image in catalog_images:
            if image.label and not any(same_image(image, previous) for previous in recent):
                print(image.label)
    else:
        print(f"Проверено {len(args.plans)} монтажных планов. Повторов за предыдущие {WINDOW} Shorts нет.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
