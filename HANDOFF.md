# Harmonia 개발 인수인계 · v0.12

Windows x64에서 최대 8명이 아바타로 모여 화음을 맞추고 방장이 제어하는 공통 반주에 맞춰 노래하는 프로그램이다. 목표는 Steam 출시이며 현재는 개발용 빌드다. [기획](Harmonia-Plan.md)과 [개발 지침](AGENTS.md)을 함께 참고한다.

## 다른 PC에서 시작하기

Git, Windows PowerShell 5.1, .NET Framework 4.x의 64비트 컴파일러가 필요하다. 온라인 연습실에는 Chrome 또는 Edge가 필요하다. 아래 명령은 새 폴더를 만들 상위 디렉터리에서 실행한다.

```powershell
git clone https://github.com/WonYoungLab/harmonia.git
Set-Location harmonia
git status -sb
git log -1 --oneline
Test-Path "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
.\Harmonia-0.12.exe
```

기존 복제본은 로컬 변경을 확인한 뒤 main에서 `git pull --ff-only origin main`으로 갱신한다. 실행만 할 때는 컴파일러가 필요 없다. Codex에서 저장소 루트를 열고 다음과 같이 요청하면 된다.

> AGENTS.md와 HANDOFF.md를 읽고 현재 브랜치와 변경 사항을 확인해 줘. v0.12 검증 결과를 확인하고 적응형 버퍼의 대기 시간 회수와 연속 손실 개선부터 진행해 줘.

## 현재 구현

|영역|시작 파일과 동작|
|---|---|
|데스크톱|[Build-Opus.ps1](Build-Opus.ps1)이 [AudioLab.cs](AudioLab.cs)의 장치 모니터와 [OpusWindow.cs](NativeOpus/OpusWindow.cs)의 테스트 창을 포함해 빌드한다.|
|온라인 연습실|[Harmonia-0.10.cs](Harmonia-0.10.cs)와 [Harmonia-0.10.html](Harmonia-0.10.html)을 재사용하므로 연습실에는 0.10이 표시된다. 브라우저 입력 또는 [VoiceBridge10.cs](VoiceBridge10.cs)의 WASAPI 입력을 WebRTC로 보낸다.|
|네이티브 시험|[OpusTrial.cs](NativeOpus/OpusTrial.cs)에서 실제 합창 마이크 8개를 20초간 재생해 루프백 UDP 56경로로 송수신한다. [Playout.cs](NativeOpus/Playout.cs)에서 변동과 손실을 재현해 고정·적응형 버퍼를 비교한다. 온라인 방에는 아직 연결되지 않았다.|
|샘플과 라이선스|[가창 녹음](NativeOpus/CREDITS.md), [Opus 라이선스](NativeOpus/LICENSE.txt), [기존 연습실 음원](RealChoir/CREDITS.md)을 유지한다. 빌드에 필요한 PCM과 DLL이 저장소에 포함되어 있다.|

연습실은 localhost 포트 38501을 사용한다. v0.10·v0.11과 동시에 실행하지 않는다. 공개 방 서버와 TURN 서비스는 포함되지 않는다. PC 간 수동 연결은 [방 연결 안내](Harmonia-0.7-Guide.md), 입력 장치와 송신은 [v0.10 안내](Harmonia-0.10-Guide.md)를 참고한다.

## 검증

저장소 루트에서 실행한다. 기존 결과를 보존하려면 별도 복제본에서 진행한다. 스크립트는 한 번에 하나씩 실행한다.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Opus.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Playout.ps1
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\Test-OpusWindow.ps1
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\Test-OpusWindow.ps1 -MixedAdaptive
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Latency.ps1 -Opus
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Opus.ps1
```

1. 빌드는 루트의 Harmonia-0.12.exe를 교체한다. 파일이 잠겼다면 실행 중인 프로그램을 종료한다.
2. 큐 시험은 5·10·20 ms의 순서, 중복, 마감 경계, 누락과 복귀를 검사한다. 창 시험은 숨김 창에서 기본 및 모의 변동·적응형 설정으로 각각 20초 측정 후 수신음 버튼 활성화를 확인한다. 실제 스피커 재생은 별도로 확인한다.
3. 연습실 회귀 시험은 38502·38503 포트와 Chrome 또는 Edge의 가상 입력을 사용한다. 브라우저를 찾지 못하면 Test-Latency.ps1의 설치 경로를 확인한다. v0.11과 v0.12에서 56방향 신호, 8명 정원, 방장 전용 반주 제어, 8인 동시 반주, 중간 입장 및 개인 음량 시험을 통과했다.
4. 네이티브 시험은 [결과 폴더](NativeOpus/Results-0.12)의 WAV 12개와 CSV를 교체한다. [비교 페이지](NativeOpus/Results-0.12/index.html)는 복제한 PC에서 브라우저로 연다.

### v0.11 기준값

48 kHz, 1인당 목표 96 kbps, 설정별 1회 측정에서 패킷 손실은 모두 0이었다. 5 ms는 4,001주기 중 4회 기한을 넘겼다. 10 ms와 20 ms는 초과가 없었다. 기본값인 10 ms의 로컬 추정 중앙값은 14.07 ms, 95백분위는 15.34 ms였다. 기기별 결과는 달라질 수 있다. 인터넷과 실제 마이크·헤드폰을 포함한 8인 시험은 남아 있다. [측정 방법](NativeOpus/README.md)과 [원시 수치](NativeOpus/Results/measurements.csv)를 참고한다.

## v0.12 검증 결과

Windows x64 빌드 26300, Ryzen 7 5800H에서 빌드, 큐 시험, 숨김 창 2종, 가상 입력 연습실 회귀와 네이티브 6개 조합을 통과했다. 기존 v0.11 EXE와 측정 파일은 유지했다. [측정 방법](NativeOpus/README.md)과 [CSV](NativeOpus/Results-0.12/measurements.csv)를 참고한다.

- 8인 56경로, 같은 PC의 UDP 루프백과 녹음 입력, 48 kHz, 목표 96 kbps/인, 각 1회. 실제 UDP 손실은 모두 0이었다. 무변동 고정 20 ms 버퍼에서 처리 주기 초과는 5 ms 4/4,017, 10 ms 0/2,009, 20 ms 0/1,005였다. 나머지 10 ms 조합도 모두 0/2,009였다.
- 10 ms 혼합 시드 12012에서 모의 손실은 양쪽 모두 699개다. 고정 대비 적응형의 마감 초과는 24,656→5,185개, PLC는 25,355→5,884프레임으로 감소했다. 로컬 추정 P95는 35.00→54.86 ms, 최장 연속 PLC는 140→210 ms로 늘었다. 대기 증가 시 30 ms 정지 구간이 생긴다. 청취 WAV는 이 구간을 제외한다. 기본은 무변동·고정 20 ms, 10 ms 프레임이다.

## 다음 개발 제안

1. 시드와 변동 강도를 바꿔 반복 측정한다. 긴 연속 PLC와 버퍼 확장 시 정지를 줄이고 안정 구간에서 대기를 회수하는 방식을 비교한다. 실제 재생 시간축의 청취본과 장치 청취 시험을 추가한다.
2. 별도 PC 간 인증·암호화된 경로에서 실제 마이크와 유선 헤드폰 지연, 반주 시작 시각 편차를 확인한다. 로컬 시험 패킷은 외부로 보내지 않는다. 온라인 적용과 Steam 배포·서명은 후속 작업이다.
