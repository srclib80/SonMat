# 어종 분류 데이터셋 조사 (PoC 5종)

조사일: 2026-11-12

PoC 대상: 감성돔, 우럭(조피볼락), 광어(넙치), 고등어, 농어 + "기타" 클래스

## 요약

| 어종 | AI Hub | iNaturalist | Roboflow | 확보 난이도 |
|---|---|---|---|---|
| 감성돔 | ◎ 약 10만 장 | ○ | ○ | 쉬움 |
| 우럭(조피볼락) | ◎ 약 10만 장 | ○ | ○ | 쉬움 |
| 광어(넙치) | ◎ 약 10만 장 | ○ | ○ | 쉬움 |
| 고등어 | ✕ | ○ | ? | **보통: 별도 수집 필요** |
| 농어 | ✕ | ○ | ? | **보통: 별도 수집 필요** |

## 1. AI Hub: 어류 개체 촬영 영상 (1순위)

- 넙치, 조피볼락, 참돔, 감성돔, 돌돔 **5종, 각 10만 장 이상, 총 약 50만 장** (이미지 + JSON 라벨)
- 원래 용도는 양식장 어종·성장단계·어병 식별. 같은 5종의 **어류 행동 영상**(수중 유영) 데이터도 있음
- 참돔·돌돔도 들어 있어 MVP에서 어종을 늘릴 때 그대로 쓸 수 있음
- **주의할 점: 도메인 차이.** 양식장이나 수조 환경의 사진이라, 낚시꾼이 손에 들거나 바닥에 놓고 찍은 사진과 다름. 그대로 학습하면 실제 앱 사진에서 정확도가 떨어질 수 있으므로 낚시 사진을 함께 섞어야 함
- 받는 방법: aihub.or.kr 회원가입 → 데이터 신청·승인 → 다운로드 (**사용자가 직접 진행**)
- 이용 조건(상업적 이용, 재배포 가능 여부)은 신청 시 약관에서 확인 필요
- 링크: https://aihub.or.kr/aihubdata/data/view.do?currMenu=115&topMenu=100&aihubDataSe=data&dataSetSn=154
  (같은 데이터로 만든 분류 과제 예시: https://aifactory.space/task/2331/overview)

## 2. iNaturalist Open Data (고등어·농어 보충, 실제 낚시 사진)

- AWS Open Data에 공개된 생물 사진 7천만 장 이상. **AWS 계정 없이 무료로 받을 수 있음**
- 메타데이터 CSV(observations / photos / taxa / observers)로 학명과 라이선스를 필터링할 수 있음
- 낚시꾼이 올린 **손에 든 물고기 사진이 많아** 앱의 실제 사용 환경과 가까움
- **라이선스 주의:** 사진마다 라이선스가 다르고, 기본값은 CC BY-NC(비상업). **상업용으로는 CC0 / CC BY만 사용**하고 출처를 표기해야 함
- 대상 학명
  - 고등어: *Scomber japonicus*
  - 농어: *Lateolabrax japonicus*
  - 감성돔: *Acanthopagrus schlegelii*
  - 우럭: *Sebastes schlegelii*
  - 광어: *Paralichthys olivaceus*
- 링크: https://registry.opendata.aws/inaturalist-open-data

### 실제 확인 결과 (2026-11-12, 관찰 기록 수, 등급 무관)

| 어종 | CC0 / CC BY (상업 가능) | CC BY-NC (비상업) | 전체 |
|---|---|---|---|
| 감성돔 | 41 | 480 | 648 |
| 우럭 | 1 | 161 | 196 |
| 광어 | 0 | 95 | 128 |
| 고등어 | 39 | 511 | 753 |
| 농어 | 14 | 330 | 402 |

- 상업 가능 사진은 사실상 없음 → **결정: CC BY-NC까지 받되 PoC 기술 검증용으로만 사용**
  - 저장 위치를 `commercial/`과 `noncommercial/`로 나누고, 사진마다 라이선스·저작자를 `manifest.jsonl`에 기록
  - **출시 모델은 AI Hub + 직접 수집 + CC0/CC BY로만 다시 학습** (NC로 학습한 가중치는 출시 앱·서버에 넣지 않음)
- 사진 유형이 섞여 있음: 손에 들거나 바닥에 놓은 조과 사진, 수중 사진(광어는 모래 속에 숨은 사진이 많음), 배 쪽 사진, 여러 마리가 겹친 사진
  → `scripts/curate_inat.py`로 세그멘테이션을 돌려 한 마리가 깔끔하게 잘리는 사진만 자동 선별
- 수집: `uv run python scripts/fetch_inat.py` / 선별: `uv run python scripts/curate_inat.py`

## 3. Roboflow Universe (보조)

- 감성돔(black porgy), 조피볼락(Korea rockfish), 넙치(olive flounder), 참돔, 돌돔 클래스를 가진 공개 데이터셋이 여러 개 있음 (최대 약 5,800장)
- AI Hub 데이터에서 파생된 것으로 보임. 라이선스는 데이터셋마다 직접 확인 필요
- 링크: https://universe.roboflow.com/search?q=class:korea+rockfish

## 4. 직접 수집 (MVP 이후 핵심)

- 낚싯배 선장·낚시점 제휴로 실제 조과 사진 확보 (저작권 동의서 필수)
- 앱 출시 후에는 사용자가 확정한 라벨이 쌓여 데이터가 계속 늘어나는 구조를 만듦

## 추천 진행 순서

1. **AI Hub 신청** (감성돔·우럭·광어). 승인까지 시간이 걸리므로 가장 먼저
2. **iNaturalist에서 5종 CC0/CC BY 사진 수집** → 고등어·농어를 보충하고, 나머지 3종의 낚시 사진도 함께 확보
3. "기타" 클래스: iNaturalist의 다른 바다 어종 사진으로 구성
4. 수집한 이미지에 `sonmat_ml.segment`를 적용해 **물고기만 잘라낸 버전으로도 학습**해 배경 영향을 줄임 → 두 방식의 정확도 비교

## 세그멘테이션 프로토타입 결과 (참고)

- 모델: Grounding DINO base("a fish.") + SAM 2.1 hiera-large. 둘 다 Apache-2.0
- 테스트: Wikimedia Commons의 자유 라이선스 사진 12장 (`ml/data/samples/CREDITS.json`)
- 결과: 10장 성공(SAM 품질 0.96 이상, 손에 든 사진 2장 포함), 2장은 "재촬영"으로 판정
  - 실패한 사진은 물고기가 화면을 꽉 채운 클로즈업, 여러 마리가 쌓인 더미
  - 이때 SAM 품질이 0.2 미만으로 떨어져서, 품질 0.5 미만이면 다시 찍도록 안내하게 함
- 속도: RTX 3080 Ti에서 장당 약 0.4초 (모델 로드는 처음 한 번만, 수 초)
