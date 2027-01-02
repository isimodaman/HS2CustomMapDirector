# Changelog / 変更履歴

## v0.1.0.0 — 2027-01-03

### Added / 追加

- First version. At the start of H, notes each character's whole-body bone (`cf_N_height`, position and rotation), butt bones and joint correction. At the end of H, right after Better H Scenes stops, puts them back and removes the joint correction Better H Scenes added, so Better H Scenes' offsets do not carry over into the ADV after H. Logs every bone it puts back (`[BHSFIX]`).
  初版。H の始まりに、キャラごとに全身の骨（`cf_N_height` の位置と向き）・お尻の骨・関節補正を控える。H の終わり、Better H Scenes が止まった直後に控えの値へ戻し、Better H Scenes が足した関節補正を外す。これで Better H Scenes の補正が H の後の ADV に残らない。戻した骨はログに出す（`[BHSFIX]`）。
