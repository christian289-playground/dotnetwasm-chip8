# GitHub CLI 계정

이 저장소에서는 GitHub CLI를 항상 `christian289` 계정으로 사용한다.

- `gh` 명령이나 원격 git 작업(`push`, `fetch`, `pull`) 전에 활성 계정을 확인하고, 다르면 전환한다.

  ```sh
  gh api user --jq .login          # christian289 여야 한다
  gh auth switch -u christian289
  ```

- `GH_TOKEN`/`GITHUB_TOKEN` 환경 변수가 있으면 전환한 계정보다 우선하므로, 설정되어 있으면 해제한다.
- 원격 저장소: `christian289-playground/dotnetwasm-chip8`
- 커밋은 `feat: 모래 도구 추가`처럼 관례형 접두사와 한글 설명으로 나눈다. 푸시는 요청된 배포 범위에서만, 로컬 검증을 마친 뒤 한 번으로 모은다. 강제 푸시하지 않는다.

# .NET WebAssembly 실험실

- Blazor 없이 `Microsoft.NET.Sdk.WebAssembly`를 쓴다. 계산은 C#, 입출력은 JS로 분리한다. 캔버스는 프레임당 한 번 RGBA 버퍼를 넘긴다. 픽셀마다 JS를 호출하지 않는다.
- GitHub Pages는 정적 호스팅이다. COOP/COEP 헤더나 공유 메모리에 의존하지 않는다. .NET은 단일 스레드로 실행한다. 별도 Worker는 메시지만 주고받는다.
- `dotnetwasm-toy`는 목록만 제공한다. `dotnetwasm-{sand,ray,chip8,inspector,playground}`는 각각 독립 저장소와 Pages 사이트다. 사이트 간 이동은 공개 주소로, 사이트 내부 모듈·워커·리소스는 상대 경로로 참조한다. 사용자 파일과 코드는 브라우저에서만 처리한다.
- 각 저장소에서 `npm ci`, `npm run build`, `npm test`로 해당 저장소의 하위 경로를 확인한다. GitHub Actions에서 검증된 정적 파일만 Pages에 직접 배포한다. 앱은 `publish/wwwroot`를 기준으로 `_framework`를 빠뜨리지 않는다. Jekyll을 거치지 않는다. 브랜치 게시로 바꿀 때는 게시 루트에 `.nojekyll`이 필요하다.

# CHIP-8 에뮬레이터

## 사용 기술과 역할

- .NET 10과 `Microsoft.NET.Sdk.WebAssembly`로 C#으로 작성한 CHIP-8 인터프리터를 브라우저에서 실행한다. `src/Emulator.cs`의 `[JSExport]` 메서드가 롬 로드, 명령 실행, 키 입력, 화면과 CPU 상태 조회를 담당한다.
- `src/wwwroot/main.js`는 키보드·포인터 입력을 16개 키에 매핑하고, Canvas 2D로 화면을 표시한다. 사용자가 소리를 켜면 Web Audio API로 소리 타이머에 맞춰 사각파를 낸다.
- Node.js 빌드 스크립트는 `dotnet publish` 결과의 `wwwroot`를 `artifacts/site`로 옮긴다. `scripts/smoke.mjs`는 Playwright로 Chrome에서 하위 경로 로딩, 단계 실행, 키 입력, 롬 오류와 복구를 검사한다.

## 구현 방식

- `src/Assembler.cs`와 `src/Roms.cs`로 직접 만든 게임과 점검 예제를 CHIP-8 명령 바이트로 조립한다. 외부 롬은 확장자와 관계없이 브라우저에서 바이트로 읽는다. 두 경로 모두 `src/Machine.cs`가 `0x200`부터 적재하고 2바이트씩 명령을 해석한다.
- `requestAnimationFrame`에서 경과 시간을 누적해 초당 60프레임을 기준으로 실행한다. 속도 설정은 프레임당 명령 수다. 한 명령씩 실행할 때도 같은 수만큼 명령을 실행하면 지연·소리 타이머가 한 칸 줄어든다.
- 흑백 화면 한 줄을 64비트 정수 하나로 저장한다. 스프라이트를 XOR로 그릴 때 켜진 점이 꺼지면 `VF`에 충돌을 기록한다. C#이 화면을 고정된 RGBA 버퍼로 변환하고 `src/wwwroot/lab.js`가 그 메모리를 `ImageData`로 참조해 한 번에 그린다.

## 기술적 한계

- 고전 COSMAC VIP 방식의 64×32 흑백 CHIP-8만 대상으로 한다. 시프트는 `VY`를 원본으로 쓰고 `FX55`·`FX65` 실행 후 `I`가 증가한다. 다른 규칙을 전제한 롬은 결과가 다를 수 있으며 SUPER-CHIP·XO-CHIP 확장 명령은 지원하지 않는다.
- 메모리는 4,096바이트, 롬은 최대 3,584바이트, 호출 스택은 16단계다. 빈 파일과 용량을 초과한 파일은 기존 롬을 유지한 채 거절한다. 실행 중 미지원 명령이나 메모리·스택 범위 오류를 만나면 해당 주소와 원인을 표시하고 멈춘다.
- 실제 기기의 클록을 재현하지 않는다. 프레임 호출 사이의 경과 시간을 최대 100밀리초만 반영하므로, 백그라운드 탭으로 돌아오면 게임과 타이머가 실제 시간보다 덜 진행돼 있을 수 있다.
