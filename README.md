# JUNGBIN OS — 박정빈 포트폴리오

사이트: https://heye3222-cmd.github.io/jungbin-os/

컴퓨터 바탕화면처럼 생긴 포트폴리오입니다. 사이트 전체가 `index.html` 파일 하나에 들어 있고,
사진·영상·360° 화면·월드 데이터는 `assets/` 폴더에 있습니다.
이 저장소(main)에 올리면 GitHub Pages가 1분쯤 뒤에 사이트에 반영합니다.

```
index.html          사이트 전체 (글, 디자인, 동작)
og.png, icon.png    링크 공유 미리보기 이미지, 홈 화면 아이콘
assets/p1/          PFA 페이지 이미지와 모션 포스터
assets/vr/<id>/     VRChat 커미션 360° 화면 (의상마다 폴더 하나)
assets/vr/world1/   걸어 다니는 월드 데이터
tools/              Unity에서 360° 화면·월드를 만드는 도구
```

---

## 1. 글만 고칠 때 (프로그램 설치 필요 없음)

1. GitHub에서 이 저장소의 `index.html`을 열고 오른쪽 위 연필(Edit) 버튼을 누릅니다.
2. `Ctrl+F`로 아래 이름을 찾아 따옴표 안의 글만 바꿉니다.

   | 고칠 곳 | 찾을 이름 |
   |---|---|
   | 자기소개 포스트잇 (학교, 연락처, 키워드, 스킬) | `const ME` |
   | PFA 페이지 | `function caseP1()` |
   | VRChat 커미션 (제목, 날짜, 의상 이름, 콘셉트, 사용 에셋) | `const VR_WORKS` |
   | 월드 소개 | `const WORLDS` |
   | 월드 안 물건 이름·설명 | `const WD_THINGS` |
   | JB.fm 노래 목록 | `const TRACKS` |

3. `Commit changes`를 누르면 1분쯤 뒤 사이트에 반영됩니다. 안 바뀌어 보이면 `Ctrl+F5`.

따옴표(`"`)나 쉼표를 지우면 사이트가 멈출 수 있으니 글자만 바꾸세요.
잘못됐을 때는 저장소의 History에서 이전 버전으로 되돌릴 수 있습니다.

---

## 2. 커미션을 하나 더 넣을 때

### 2-1. Unity에서 360° 사진 찍기

원본 프로젝트는 건드리지 말고 **복사본**에서 합니다.

1. 프로젝트 폴더를 통째로 복사합니다.
2. 복사본의 `Assets/Editor/` 폴더에 `tools/TurntableCapture.cs`와 서 있는 포즈 클립을 넣습니다.
   포즈는 유료 에셋이라 저장소에 없습니다. 지금까지는 uminato 포즈 팩의 `Stand 普通A`를 `StandA.anim`으로 복사해 썼습니다.
3. PowerShell에서 실행합니다 (Unity 2022.3.22f1 기준, 경로는 바꿔서):

```powershell
& "C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe" -batchmode -projectPath "C:\작업\복사본" -executeMethod TurntableCapture.Run -logFile render.log -scene "Assets/씬이름.unity" -clips "Assets/애니메이션/의상1.anim|Assets/애니메이션/의상2.anim" -keys "outfit1|outfit2" -poses "Assets/Editor/StandA.anim" -out "C:\작업\render" -frames 72 -w 1200 -h 1800 -ss 2 -studio 1
```

자주 쓰는 옵션:

| 옵션 | 뜻 |
|---|---|
| `-studio 1` | 씬 조명 대신 카메라 쪽 흰 조명 (씬이 어둡거나 배경판이 있을 때) |
| `-off "경로|경로"` | 날개 같은 소품 숨기기 |
| `-hang "본이름,..."` | 옆으로 뻗은 소매·끈을 아래로 늘어뜨리기 |
| `-prefab "Assets/.../원본.prefab"` | 씬 없이 원본 모델만 찍기 (베이스 모델 보기용) |
| `-shapeall "Shape=100"` | 몸과 옷에 같은 블렌드셰이프 적용 |

**넣기 전에 꼭 확인할 것:** 발(신발 뚫림), 무릎, 짧은 치마의 뒷모습. 뚫리거나 노출이 있는 의상은 빼 왔습니다.

### 2-2. 사이트용으로 압축하기

Python과 Pillow가 필요합니다 (`pip install pillow`).

```powershell
python tools/pack.py "C:\작업\render\outfit1=>assets\vr\w11\outfit1" "C:\작업\render\outfit2=>assets\vr\w11\outfit2"
```

의상마다 `t.bin`(72장 묶음, 약 1MB), `0.webp`(첫 장), `00~71.webp`(확대용 큰 사진)가 생깁니다.

### 2-3. 사이트에 넣기

1. `assets/vr/<새 id>/` 폴더를 저장소에 올립니다 (GitHub 웹: Add file → Upload files 에 폴더째 끌어다 놓기).
2. `index.html`의 `const VR_WORKS` 목록에 항목을 하나 추가합니다. 위의 항목을 복사해서 바꾸면 됩니다.

```js
{ id:"w11", title:"커미션 11", date:"2026.12", base:"시나노", tools:"Unity, lilToon, Modular Avatar",
  outfits:[{k:"outfit1", n:"의상 이름", a:"에셋 이름"}, {k:"outfit2", n:"의상 이름", a:"에셋 이름"}],
  desc:"콘셉트 설명",
  credit:"시나노, 에셋 (제작자), 에셋 (제작자)" },
```

`id`는 폴더 이름과, `k`는 의상 폴더 이름과 같아야 합니다.
목록에 적힌 순서대로 화면에 나옵니다. 지금은 날짜 순서(오래된 것부터)로 커미션 01~10을 매겨 두었으니, 새 작업은 날짜에 맞는 자리에 넣고 번호를 이어 주세요.
고객 이름은 허락을 받기 전에는 쓰지 않고 "커미션 NN"으로 적어 왔습니다.
`base`가 `const BASES`에 있는 이름(시나노, 시오)이면 "원본 모델 보기" 버튼이 생깁니다.

---

## 3. 월드를 바꾸거나 새로 넣을 때

`tools/WorldExport.cs`와 `tools/LMDecode.shader`를 복사본의 `Assets/Editor/`에 넣고 실행합니다.

```powershell
& "C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe" -batchmode -projectPath "C:\작업\월드복사본" -executeMethod WorldExport.Run -logFile world.log -scene "Assets/씬.unity" -out "C:\작업\world" -rawlm 1 -nonormal 1 -items "tools/world1_items.txt"
```

- `-rawlm 1`은 꼭 넣습니다 (없으면 벽에 얼룩이 생깁니다).
- `-items` 파일은 집을 수 있는 물건 목록입니다 (`1|종류|경로` = 옮길 수 있음, `0|종류|경로` = 설명만).
- 나온 파일을 `assets/vr/world1/`에 덮어쓰고, 새 물건 종류는 `const WD_THINGS`에 이름과 설명을 넣습니다.
- 스폰이 지붕 위 같은 곳이면 `-spawn "x,y,z,방향"`으로 바닥 위치를 정해 줍니다.

---

## 참고

- 360° 화면은 화면에 가까운 아바타부터 받고, 멀리 지나간 아바타는 메모리에서 비웁니다.
- 큰 사진(`NN.webp`)은 멈추거나 확대할 때만 받습니다.
- 월드는 WebGL로 직접 그리며, 들어갈 때만 데이터(약 8MB)를 받습니다.
