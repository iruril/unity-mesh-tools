# Skeletal Mesh Cutter

Unity 6에서 스킨드 메시를 절단하고 마스크, 단면 UV, 래그돌을 설정하는 에디터 패키지입니다.

## 설치

1.7부터 Unity 6과 ProBuilder 6.1.4를 사용합니다. Unity 2022.3 프로젝트는 기존 1.6.0을 유지합니다.

Unity Package Manager에서 **Install package from git URL**을 선택하고 아래 주소를 입력합니다.

```text
https://github.com/iruril/unity-mesh-tools.git?path=/Packages/com.mesh-tools.skinned-mesh-cutter#v1.9.0
```

디스크에서 설치할 때는 `Packages/com.mesh-tools.skinned-mesh-cutter/package.json`을 지정합니다.

## 모델과 메시 선택

1. `Tools > Skeletal Mesh Cutter`를 엽니다.
2. `모델 루트`에 작업할 모델을 지정합니다. 하위 SkinnedMeshRenderer가 기본으로 모두 선택됩니다.
3. 절단할 메시를 선택하고 작업 포즈를 지정합니다. 원본에서 렌더러를 꺼 둔 메시도 선택하면 편집 미리보기에 표시됩니다.
4. `절단` 탭에서 절단 평면과 대상 본을 설정합니다. 선택한 메시에는 같은 월드 평면이 적용됩니다.

절단 미리보기와 콜라이더 선택 화면에는 체크된 메시와 그 본에 연결된 콜라이더가 표시됩니다. 공유 본은 연결된 메시가 하나라도 체크되어 있으면 표시됩니다. 체크를 다시 켜면 저장된 마스크와 콜라이더 제외 설정을 다시 사용할 수 있습니다.

출력은 메시별 이름, 부모 계층, 재질과 본 연결을 보존합니다.

## 절단 출력의 본 연결

모델 설정에서 **출력에 원본 본 연결 저장**을 켜면 각 출력 프리팹에 `SkinnedMeshCutBoneMap`이 추가됩니다. PART와 REMAIN의 가지를 각각 설정할 수 있습니다. **씬에서 영향 본 보기**를 누르면 포함 가지는 초록색 점, 제외 가지는 빨간색 원으로 표시됩니다.

**점 하나를 클릭**하면 그 본과 모든 자손이 함께 제외되거나 포함됩니다. 끝 본도 한 점씩 바꿀 수 있습니다. 제외된 가지 안에서 일부만 다시 포함하면 형제 가지의 제외는 유지됩니다. 점이 겹칠 때는 흰 테두리와 본 이름으로 대상을 확인하세요. 스키닝에 필요한 본과 그 부모 경로는 제외 설정에서도 출력에 보존됩니다.

전용 편집 창에서 같은 표시를 사용하려면 `SkinnedMeshCutterWindowBase.BuildSceneBonePlan`으로 본 목록을 제공하고 `StoreSceneBoneExclusions`에서 수정된 제외 목록을 저장합니다. `StartSceneBonePreview()`와 `StopSceneBonePreview()`로 표시를 전환합니다. REMAIN 쪽을 표시할 때는 `SceneBonePreviewSide`에 -1을 반환합니다.

출력에 면이 있는 스킨의 루트 아래에서 보조 본을 보존합니다. 제외한 가지에서도 실제 가중치가 있는 본, 스킨 루트와 필수 상위 경로는 남습니다. 한쪽에만 남은 부속 스킨의 독립 골격은 그쪽에 포함됩니다. 별도로 선택한 물리 구성에는 추가 Transform이 필요할 수 있습니다.

런타임 어셈블리 `MeshTools.SkinnedMeshCutter`의 `MeshTools.Dismemberment.SkinnedMeshCutBoneMap`을 사용합니다. 인수는 제작할 때 선택한 모델 루트에 대응하는 인스턴스입니다. 같은 부모 아래의 본 이름은 고유해야 합니다. 대응하는 본 계층과 바인드 포즈가 같은 모델에 사용합니다.

```csharp
var map = piece.GetComponent<SkinnedMeshCutBoneMap>();
map.BindToSource(actorModel);  // 붙어 있는 조각의 스킨이 원본 본을 직접 사용한다.
map.CopyPoseFrom(actorModel);  // 분리 직전 한 번 호출해 자체 골격으로 전환한다.
```

호출 전 출력 계층을 제작 상태로 두고 물리 시뮬레이션은 자세 적용 후 시작합니다. 출력 피벗은 원본 모델을 기준으로 배치됩니다. 피벗에 0 스케일이나 전단이 생기는 부모 조합은 지원하지 않습니다. 두 출력은 같은 원본 본을 독립적으로 사용할 수 있습니다.

같은 캐릭터의 자세를 반복해서 읽을 때는 원본 쪽에 본 대응을 보관할 수 있습니다. 조각마다 해당 출력 프리팹으로 한 번씩 준비합니다.

```csharp
var source = piecePrefab.ResolvePoseSource(actorModel);
piece.CopyPreparedPose(source);
```

`source`는 같은 출력 프리팹의 다른 인스턴스에도 사용할 수 있습니다. 원본의 본 이름, 계층, 모델이 바뀌면 다시 준비하세요. 준비된 복사 사이에는 출력의 본과 스킨 연결을 그대로 유지하세요. `BindToSource`로 다시 연결한 스킨은 다음 `CopyPreparedPose`가 독립 골격으로 돌려놓습니다.

## 마스크와 단면 UV

- `마스크` 탭의 `마스크 편집 메시`에서 메시를 전환하며 독립적으로 칠합니다.
- `단면·UV` 탭에서 절단면의 재질과 UV를 조정합니다.
- `출력` 탭에서 공용 프리셋을 저장하면 메시 선택, 메시별 마스크, 콜라이더 제외 설정을 함께 저장합니다.
- 기존 단일 메시 공용 프리셋도 불러올 수 있습니다.

## 물리 본과 콜라이더

1. `절단` 탭에서 기존 래그돌 또는 자동 래그돌을 선택합니다.
2. `씬에서 콜라이더 선택`을 누릅니다. 초록은 포함, 빨강은 제외 상태입니다.
3. 콜라이더 내부나 선을 클릭하면 해당 콜라이더 하나를 전환합니다. `모두 포함`, `모두 제외`도 사용할 수 있습니다.
4. Esc를 눌러 선택을 마칩니다.

콜라이더 제외는 분리 파츠인 PART에 적용됩니다. 나머지 메시인 REMAIN은 자체 절단 결과의 물리를 사용합니다.
물리 콜라이더가 모두 제외된 본은 출력 Rigidbody와 연결 Joint도 제거합니다. 본 Transform과 스킨 연결은 보존합니다.

절단면과 교차하지 않는 콜라이더는 원래 종류와 설정을 유지합니다. 축과 일치하는 BoxCollider 절단은 중심과 크기를 조정하고, 비스듬한 Box 및 잘린 Sphere·Capsule은 Convex MeshCollider로 변환합니다. 기존 MeshCollider는 원본 메시와 설정을 유지합니다.

## 래그돌 자동 생성

- Bz Ragdoll Helper가 설치되어 있으면 해당 생성기를 우선 사용합니다.
- Bz가 없으면 Unity 내장 Ragdoll Builder를 사용합니다. Bz 설치는 선택 사항입니다.
- Unity 내장 생성기는 기본 11개 강체를 구성합니다. 별도 손·발 강체 추가 옵션은 Bz 사용 시에만 활성화됩니다.
- 기존 래그돌 참조를 복사하는 기능은 생성기 설치 여부와 관계없이 사용할 수 있습니다.

## 부분 래그돌 구동

`RagdollMuscleRig`는 표시 루트와 같은 씬에 물리 골격을 한 번 복제해 보관합니다. 물리 프리팹에는 고유한 이름의 강체와 부모를 연결하는 CharacterJoint가 필요합니다. 애니메이터와 렌더러는 복제본에서 끕니다. 표시 본은 강체와 이름이 같아야 하며, 배열에는 지지 본, 구동할 자식 본, 전신 전환 때만 쓸 나머지 본을 부모 순서로 넣습니다.

1. `new RagdollMuscleRig(prefab, actor, sources, drivenCount)`로 준비합니다. `sources[0]`이 지지 본이며 `drivenCount`는 지지 본을 제외한 개수입니다.
2. 필요하면 구동 전에 `UseRestLimits(index, tip)`으로 가동 범위를 보정합니다. 순번은 지지 본 다음부터 0이며 전신용 본도 포함합니다. 한쪽으로 접히는 팔꿈치와 무릎에는 각각 손과 발을 끝 본으로 넘깁니다. 주축이 양방향으로 움직이는 관절은 끝 본을 생략합니다.
3. `Begin()`으로 현재 자세를 읽고, 구동할 본마다 `SetDrive(index, stiffness, damping, torqueLimit)`를 지정합니다. 회전 강성은 N·m/rad, 감쇠는 N·m·s/rad, 토크 상한은 N·m입니다. 구동 인덱스 0은 `sources[1]`입니다.
4. `TryImpulse(index, point, impulse)`에 월드 작용점(m)과 충격량(N·s)을 전달합니다. 고정 물리 틱 직전에 `Step(Time.fixedDeltaTime)`을 한 번 호출합니다.
5. 애니메이션 평가 전에 `RestorePose()`, 평가 후에 `Present(Time.deltaTime, weight)`를 호출합니다. 가중치는 0부터 1입니다. 부분 구동은 외부 이동을 유지하면서 회전만 표시합니다.
6. 이동 주체와 캡슐 충돌을 중지한 뒤 `Release(velocity)`로 전신 물리에 넘길 수 있습니다. 속도는 월드 기준 m/s입니다. 이때도 표시와 물리 갱신을 계속합니다.
7. `Stop()`은 구동과 대기 중인 충격을 취소합니다. 같은 표시 골격에 다시 사용할 수 있습니다. 캐릭터를 제거할 때는 `Dispose()`로 별도 물리 루트까지 해제합니다.

일부 관절만 필요할 때는 `new RagdollMuscleRig(prefab, actor, sources, drivenCount, capacity)`로 최대 구동 개수를 지정합니다. `Begin()` 후 `TryEnableMuscle(index)`를 호출하면 예약한 관절과 필요한 부모가 함께 켜집니다. `IsDriven(index)`로 활성 상태를 확인하고 새로 켠 관절에도 `SetDrive`를 지정하세요. `SetPoseWeight(index, weight, maxAngle)`는 부분 구동 중 관절별 표시 비중을 0~1로 조절하고 원본에서 벗어나는 각도(도)를 제한합니다. `maxAngle`을 생략하면 180도입니다. 접지 IK를 우선할 때는 0으로 두어도 물리 계산은 유지됩니다. `Stop()` 이후 다시 시작하면 기본 관절만 켜지고 표시 비중은 1로 돌아옵니다.

`TotalMass`는 전체 질량(kg), `CenterOfMass`는 표시 자세의 월드 질량 중심(m)입니다. 비활성 복제본에서 단일 캡슐·구·상자의 자동 중심을 지원합니다. 복합 형상은 강체에 질량 중심을 명시합니다.

전신 이관 후 `IsSettled(count, maxSpeed, maxAngularSpeed)`는 첫 `count`개 본이 모두 선속도(m/s)와 각속도(rad/s) 한계 안에 있으면 참을 반환합니다. 대기 중인 충격이 있으면 거짓입니다. 골반과 가슴을 먼저 연결한 리그에서는 `IsSettled(2, .32f, 2.5f)`로 몸통을 확인할 수 있습니다. 접지와 지지 면적은 별도로 확인합니다.

지면을 탐색할 때 `Owns(collider)`로 이 리그의 충돌체를 제외할 수 있습니다. `TryImpulse`는 전신 이관 뒤에도 재사용할 수 있습니다.

### 팔로 표면을 짚기

부분 구동 중 손바닥이 닿으면 고정 틱마다 `Step` 전에 접점당 한 번 `TrySupport(index, contact, seconds, out reaction)`를 호출합니다. `index`는 힘을 전달할 구동 관절입니다. 입력은 월드 좌표입니다.

- `RagdollSupport`에 `Surface`, 손바닥 중심 `Palm`, 바깥 법선 `Normal`, 장갑 두께 `Radius`(m)를 지정합니다. 표면이 비활성화되거나 손이 떨어지면 힘을 적용하지 않습니다.
- `Pivot`은 발판의 회전 중심, `FallAxis`는 넘어지는 방향으로 회전하는 축입니다. 남은 `AngularMomentum`(N·m·s), 제동 시간 `BrakeSeconds`(s), 팔 한계 `MaxForce`(N), 정지 마찰계수 `Friction`을 전달합니다.
- 반환값이 참이면 `RagdollReaction.Point`에 `Force`(N)가 작용합니다. `RequiredForce`는 필요한 힘의 크기입니다. 지지 물체가 동적이면 반대 충격도 적용됩니다. `BrakingImpulse`는 중력 모멘트를 뺀 순 제동 각충격량이며 음수일 수 있습니다. 이를 남은 각운동량에서 한 번만 빼고, 같은 힘을 다시 입력하지 마세요.
- 고정된 루트를 쓰는 부분 리그용 접촉 제약식입니다. 지지축과 질량중심으로 회전 관성을 근사합니다. 전신 이관 후에는 PhysX의 충돌 처리를 사용합니다.

## 출력과 업데이트

`출력` 탭에서 PART와 REMAIN을 생성하고 메시·프리팹을 저장합니다. 원본 적용과 씬 생성 여부도 이 탭에서 설정합니다.

패키지를 업데이트하려면 Package Manager에서 위 Git URL의 태그를 원하는 버전으로 지정합니다.
새 설정과 패키지 수정 사항은 이후 생성하는 출력에 적용되므로, 이미 생성한 출력은 같은 절단 설정으로 다시 생성해야 합니다.

## 전용 에디터에 연결하기

`MeshTools.Dismemberment.Editor` 네임스페이스의 API를 사용합니다.

- `SkinnedMeshCutRagdoll.ApplyToSource`: `Prepare`로 준비한 물리를 원본 본에 연결하고 강체 목록을 반환합니다. 기존 강체·관절·콜라이더 참조와 설정을 재사용하며, 콜라이더가 없는 강체에만 준비한 형상을 추가합니다. Undo를 지원합니다. 애니메이션 중 키네마틱·중력 설정과 복구 상태 전환은 호출자가 관리합니다.
- `SkinnedMeshCutColliderUtility`: `Copy`로 콜라이더 하나를 복사하고, `CopyFrom`으로 같은 로컬 좌표계를 쓰는 대상의 콜라이더 구성을 교체합니다. `IncludeAttachment`는 렌더러 범위로 박스 또는 캡슐을 확장합니다. 캡슐은 반지름을 유지하며 길이와 중심만 바뀝니다. 보관 위치와 장착 위치가 다르면 월드 좌표를 콜라이더 로컬 좌표로 옮기는 행렬을 전달합니다.
- `SkinnedMeshCutModelUtility`: 하위 메시 조회, 기준 메시 선택, 저장된 경로 선택과 마스크 검증. `SelectRenderers`의 키 함수에 기존 프리셋의 경로 계산을 전달할 수 있습니다.
- `SkinnedMeshCutPreviewStage.IncludeRenderer`: 열린 미리보기 스테이지에 렌더러를 복제하고 본을 연결합니다. 같은 소스는 기존 복제본을 반환합니다.
- `SkinnedMeshCutModelPreview`: 절단 결과와 마스크 표시를 생성합니다. 갱신 전 `Clear`, 소유 편집기를 닫을 때 `Dispose`를 호출합니다. `AddMask`로 전달한 메시의 소유권은 호출자에게 있습니다.
- `SkinnedMeshCutterWindowBase`를 상속하면 `ModelOutputMaterials`와 `CreateModelOutputRenderer`로 출력 재질과 본 연결을 재사용할 수 있습니다. 출력 메시와 저장 자산은 호출자가 관리합니다.

## 라이선스

MIT License로 제공합니다. 전문은 저장소의 `LICENSE`와 패키지의 `LICENSE.md`에 있습니다. 의존 패키지에는 각 패키지의 라이선스가 적용됩니다.

### 연속 절단 API

같은 원본 스킨을 여러 부위로 나눌 때는 렌더러마다 `SkinnedMeshCutSequence`를 하나 생성하고, 각 프리셋의 원본 삼각형 마스크로 `Cut`을 호출합니다. 매 단계의 PART를 저장한 뒤 마지막 `Remainder`를 몸통으로 저장하세요. 결과와 시퀀스는 `using`으로 해제합니다. 다음 단계에서 사용할 평면과 참조 본은 해당 프리셋의 작성 자세에서 전달합니다.

출력 메시의 빈 재질 슬롯을 제거하고 같은 재질의 연속 삼각형 범위를 합치려면 `SkinnedMeshCutExportMesh.CompactMaterialSlots`의 반환값을 출력 렌더러의 `sharedMaterials`로 지정하세요.


### 절단 경계의 자세 유지

내보낼 몸통 메시에서 재질을 합치기 전에 `SkinnedMeshCutSeamBuilder.Prepare(mesh, submeshGroups)`를 호출합니다. 단면 서브메시마다 부위 번호를 주고 원본 표면에는 -1을 줍니다. 반환한 슬롯 순서대로 기존 본 배열 끝에 각 `slot.source`의 본을 덧붙이고, 이 렌더러의 `SkinnedMeshCutSeams.Configure`에 고유 표면 키와 슬롯을 전달하세요.

부위가 떨어지는 순간 `SetCut(group, anchor, true)`를 호출하면 단면과 같은 위치의 외피가 당시 모양으로 남은 기준 본을 따릅니다. 몸통 외피에도 절단될 본의 가중치가 남아 있다면 내보낼 때 `SkinnedMeshCutSeamBuilder.IncludeDetachedBranches(mesh, slots, originalBones, rootsByGroup)`를 호출하고 반환한 슬롯 배열을 사용하세요. 그룹별로 분리할 본 가지의 루트를 넘기면 해당 가중치만 같은 기준 본을 따르고, 붙어 있는 부위의 접합선과 나머지 가중치는 원래 본을 따릅니다. 여러 개체가 원본 메시를 공유할 수 있습니다. 잘린 개체는 첫 절단 때 만든 메시 사본을 재사용합니다. `Capture`와 `Restore`로 같은 출력 레이아웃 사이에 절단 자세를 전달할 수 있습니다. 복원 시 마스크로 해당 그룹을 먼저 켜고 저장한 자세를 적용하세요. 풀에 반환할 때 `ResetCuts`를 호출합니다.
