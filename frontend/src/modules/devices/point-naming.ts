/**
 * 设备点位标准中文命名与智能规则解析引擎 (Point Chinese Naming Engine)
 *
 * 核心设计目标：
 * 1. 单事实源 (SSoT)：集中收录系统中各工业设备 Profile (PalletizerRobot.V1, GantryRobot.V1, CodeReader.V1, Scale.V1, Conveyor.V1, PlcHandshake.V1)
 *    的全部已知点位标准中文名称。
 * 2. 智能模式解析 (Rule Parser)：针对工业现场拓展点位（如 IO.A.Input.*, Task.A.*, MotionParams.* 等）提供结构化模式翻译，
 *    杜绝在操作界面展示裸英文 Key。
 * 3. 优先级机制：用户自定义配置名称 > 精确字典表 > 智能规则解析器 > 词汇美化中文化。
 */

/** 基础通用点位中文映射表 */
export const COMMON_POINT_NAMES: Record<string, string> = {
  'Status.Ready': '设备就绪状态',
  'Status.Running': '设备运行状态',
  'Status.Fault': '设备故障报警',
  'Status.AutoMode': '自动运行模式',
  'Status.Stable': '测量稳定状态',
  'Status.Online': '设备在线状态',
  'Watchdog.Heartbeat': '上位机心跳看门狗',
  Heartbeat: '心跳信号',
}

/** 词汇字典（用于智能分词与组合翻译） */
const TERM_DICTIONARY: Record<string, string> = {
  Request: '请求',
  Reply: '应答',
  ReplyRequest: '握手应答',
  CommandId: '命令流水号',
  ReplyCommandId: '应答流水号',
  PickCoordX: '取料位X坐标',
  PickCoordY: '取料位Y坐标',
  PickCoordZ: '取料位Z坐标',
  PickCoordR: '取料位R轴角度',
  PrePlaceCoordX: '预放位X坐标',
  PrePlaceCoordY: '预放位Y坐标',
  PrePlaceCoordZ: '预放位Z坐标',
  PrePlaceCoordR: '预放位R轴角度',
  TargetCoordX: '目标位X坐标',
  TargetCoordY: '目标位Y坐标',
  TargetCoordZ: '目标位Z坐标',
  TargetCoordR: '目标位R轴角度',
  EchoPickCoordX: '回读取料X坐标',
  EchoPickCoordY: '回读取料Y坐标',
  EchoPickCoordZ: '回读取料Z坐标',
  EchoPickCoordR: '回读取料R轴角度',
  EchoPrePlaceCoordX: '回读预放X坐标',
  EchoPrePlaceCoordY: '回读预放Y坐标',
  EchoPrePlaceCoordZ: '回读预放Z坐标',
  EchoPrePlaceCoordR: '回读预放R轴角度',
  EchoTargetCoordX: '回读目标X坐标',
  EchoTargetCoordY: '回读目标Y坐标',
  EchoTargetCoordZ: '回读目标Z坐标',
  EchoTargetCoordR: '回读目标R轴角度',
  BoxCode: '箱体条码',
  EchoBoxCode: '回读箱体条码',
  PalletCode: '托盘垛号',
  EchoPalletCode: '回读托盘垛号',
  TargetLayer: '目标层数',
  EchoTargetLayer: '回读目标层数',
  TargetBox: '目标箱号',
  EchoTargetBox: '回读目标箱号',
  TotalLayers: '总层数',
  EchoTotalLayers: '回读总层数',
  TotalBoxes: '总箱数',
  EchoTotalBoxes: '回读总箱数',
  SuctionCups: '吸盘组选择',
  EchoSuctionCups: '回读吸盘选择',
  TaskStatus: '任务状态',
  ErrorCode: '故障代码',
  Start: '启动按钮',
  Stop: '停止按钮',
  EmergencyStop: '急停按钮',
  AlarmReset: '报警复位',
  Interlock: '安全门联锁',
  CameraAlarm: '相机报警',
  MaterialPresent: '来料检测光电',
  MaterialPress1: '压料气缸检测1',
  MaterialPress2: '压料气缸检测2',
  Confirm: '人工确认按钮',
  ClearPallet: '清垛放行按钮',
  PalletPresent: '托盘到位检测',
  StartLight: '启动指示灯',
  StopLight: '停止指示灯',
  AlarmLight: '三色报警灯',
  Buzzer: '报警蜂鸣器',
  GripperOpen: '夹爪打开输出',
  GripperClose: '夹爪关闭输出',
  BlowValve: '破真空吹气阀',
  TeachSpeed: '示教运行速度',
  AutoSpeed: '自动运行速度',
  Acceleration: '运动加速度',
  Deceleration: '运动减速度',
  SmoothFactor: '平滑过渡系数',
  JogXPositive: 'X轴正向寸动',
  JogXNegative: 'X轴负向寸动',
  JogYPositive: 'Y轴正向寸动',
  JogYNegative: 'Y轴负向寸动',
  JogZPositive: 'Z轴正向寸动',
  JogZNegative: 'Z轴负向寸动',
  JogRPositive: 'R轴正向寸动',
  JogRNegative: 'R轴负向寸动',
  GripperManualOpen: '手动开夹',
  GripperManualClose: '手动关夹',
  SuctionManualOn: '手动吸附启动',
  SuctionManualOff: '手动吸附释放',
}

/** 精确 Profile 点位映射表 */
export const EXACT_PROFILE_POINT_NAMES: Record<string, Record<string, string>> = {
  'GantryRobot.V1': {
    'Status.Ready': '设备就绪状态',
    'Status.Running': '设备运行状态',
    'Status.Fault': '设备故障报警',
    'Status.AutoMode': '自动运行模式',
    'Request.Seq': '请求流水号',
    'Response.AcceptedSeq': '受理流水号',
    'Response.RejectedSeq': '拒绝流水号',
    'Execution.DoneSeq': '完成流水号',
    'Position.X': 'X轴坐标',
    'Position.Y': 'Y轴坐标',
    'Position.Z': 'Z轴坐标',
    'Position.R': 'R轴坐标',
  },
  'CodeReader.V1': {
    'Data.LastCode': '最新读取条码',
    'Data.LastReadTime': '最后读取时间',
    'Status.Ready': '扫码器就绪状态',
    'Status.Fault': '扫码器故障报警',
  },
  'Scale.V1': {
    'Data.Weight': '当前称重读数',
    'Data.Unit': '称重计量单位',
    'Status.Stable': '称重稳定信号',
    'Status.Ready': '称重机就绪状态',
    'Status.Fault': '称重机故障报警',
  },
  'Conveyor.V1': {
    'Watchdog.Heartbeat': '本站通讯心跳',
    'Station3011.ScanRequest': '3011扫码请求',
    'Station3011.Barcode': '3011条码',
    'Station3011.ScanResult': '3011扫码结果',
    'Station3011.Status': '3011工位状态',
    'Station3012.ScaleRequest': '3012称重请求',
    'Station3012.Weight': '3012重量',
    'Station3012.WeightResult': '3012称重结果',
    'Station3012.Status': '3012工位状态',
    'Station3022.ScanRequest': '3022扫码请求',
    'Station3022.Barcode': '3022条码',
    'Station3022.ScanResult': '3022扫码结果',
    'Station3022.Status': '3022工位状态',
    'Station3026.RoutingDirection': '3026分流方向',
    'Station3026.RoutingResult': '3026分流结果',
    'Station3026.Status': '3026工位状态',
    'Station3028.PickRequest': '3028取料请求',
    'Station3028.Barcode': '3028条码',
    'Station3028.PickComplete': '3028取料完成',
    'Station3028.Status': '3028工位状态',
    'Station3032.PickRequest': '3032取料请求',
    'Station3032.Barcode': '3032条码',
    'Station3032.PickComplete': '3032取料完成',
    'Station3032.Status': '3032工位状态',
    'Recipe.Length': '配方长度',
    'Recipe.Width': '配方宽度',
    'Recipe.Height': '配方高度',
    'Recipe.Pattern': '配方花样',
    'Recipe.Quantity': '配方件数',
    'Recipe.ReadLength': '配方读取长度',
    'Recipe.ReadWidth': '配方读取宽度',
    'Recipe.ReadHeight': '配方读取高度',
    'Recipe.ReadPattern': '配方读取花样',
    'Recipe.ReadQuantity': '配方读取件数',
    'Recipe.ReadProductModel': '读取产品型号',
    'Recipe.ReadProductSpec': '读取产品规格',
    'Recipe.ReadProductColor': '读取产品颜色',
    'Recipe.ReadPackagingMethod': '读取包装方式',
    'Recipe.ReadPackagingSpec': '读取包装规格',
    'Status.Running': '输送线运行状态',
    'Status.Fault': '输送线故障报警',
    'Status.AutoMode': '输送线自动模式',
    Speed: '输送线当前速度',
    'Command.Start': '输送线启动命令',
    'Command.Stop': '输送线停止命令',
    'Command.Reset': '输送线复位命令',
  },
  'PlcHandshake.V1': {
    'Inspection.QrReqSeq': '扫码触发请求号',
    'Inspection.ScaleReqSeq': '称重触发请求号',
    'Inspection.ScaleBarcode': '称重核验条码',
    'Inspection.DoneSeq': '质检完成请求号',
    'Inspection.DoneDecision': '质检判定结果',
    'Inspection.RoutingReqSeq': '分流分配请求号',
    'Inspection.RoutingBarcode': '分流核验条码',
    'Inspection.RoutingDoneSeq': '分流完成请求号',
    'Inspection.RoutingDoneRoute': '分流执行路由',
    'Inspection.PickReqSeq': '抓取取料请求号',
    'Inspection.PickBarcode': '抓取核验条码',
    'Inspection.PickArea': '抓取目标库区',
    'Inspection.PickAcceptedSeq': '抓取受理请求号',
    'Inspection.PickDoneSeq': '抓取完成请求号',
    'Inspection.PickDoneResult': '抓取完成结果',
    'Inspection.PlaceAcceptedSeq': '放置受理请求号',
    'Inspection.PlaceDoneSeq': '放置完成请求号',
    'Inspection.PlaceDoneResult': '放置完成结果',
    'Response.QrBarcode': '扫码应答条码内容',
    'Response.QrRejectReason': '扫码异常拒绝原因',
    'Response.QrResultSeq': '扫码结果确认序号',
    'Response.WeightDecision': '称重判定结果指令',
    'Response.WeightReason': '称重异常原因说明',
    'Response.WeightResultSeq': '称重结果确认序号',
    'Response.RoutingBarcode': '分流应答校验条码',
    'Response.RoutingRejectReason': '分流异常拒绝原因',
    'Response.RoutingResultSeq': '分流结果确认序号',
    'Response.RoutingRoute': '分流目标指定路线',
    'Response.PickTaskSeq': '取料指令任务序号',
    'Response.PickTaskBarcode': '取料指令核验条码',
    'Response.PickTaskArea': '取料指令目标库区',
    'Response.PlaceTaskSeq': '放料指令任务序号',
    'Response.PlaceTaskStationId': '放料指令目标工位',
    'Response.PlaceTaskRoute': '放料指令目标路线',
    'Response.PlaceTaskPlacement': '放料指令摆放规则',
  },
  'PalletizerRobot.V1': {
    'Watchdog.Heartbeat': '上位机心跳看门狗',
    'PalletStation.Codes': '垛台编号矩阵[1..20]',
    'PalletStation.Statuses': '垛台状态矩阵[1..20]',
    'PalletStation.TotalLayers': '垛台总层数矩阵[1..20]',
    'PalletStation.TotalBoxes': '垛台总箱数矩阵[1..20]',
    'PalletStation.CurrentLayers': '垛台当前层数矩阵[1..20]',
    'PalletStation.CurrentBoxes': '垛台当前箱数矩阵[1..20]',
    // A区专属 (正交体系)
    'Status.A.Online': 'A区机械手在线状态',
    'Status.A.RunState': 'A区机械手运行状态',
    'Position.A.ActualX': 'A区X轴当前实际坐标',
    'Position.A.ActualY': 'A区Y轴当前实际坐标',
    'Position.A.ActualZ': 'A区Z轴当前实际坐标',
    'Position.A.ActualR': 'A区R轴当前实际坐标',
    'Pallet.A.CurrentCode': 'A区当前工作垛号',
    'Pallet.A.CurrentTotalLayers': 'A区当前垛总层数',
    'Pallet.A.CurrentTotalBoxes': 'A区当前垛总箱数',
    'Pallet.A.CurrentLayer': 'A区当前已码层数',
    'Pallet.A.CurrentBox': 'A区当前已码箱数',

    // B区专属 (正交体系)
    'Status.B.Online': 'B区机械手在线状态',
    'Status.B.RunState': 'B区机械手运行状态',
    'Position.B.ActualX': 'B区X轴当前实际坐标',
    'Position.B.ActualY': 'B区Y轴当前实际坐标',
    'Position.B.ActualZ': 'B区Z轴当前实际坐标',
    'Position.B.ActualR': 'B区R轴当前实际坐标',
    'Pallet.B.CurrentCode': 'B区当前工作垛号',
    'Pallet.B.CurrentTotalLayers': 'B区当前垛总层数',
    'Pallet.B.CurrentTotalBoxes': 'B区当前垛总箱数',
    'Pallet.B.CurrentLayer': 'B区当前已码层数',
    'Pallet.B.CurrentBox': 'B区当前已码箱数',

    // 兼容别名
    'Status.Online': '机械手在线状态',
    'Status.RunState': '机械手运行状态',
    'Position.ActualX': 'X轴当前实际坐标',
    'Position.ActualY': 'Y轴当前实际坐标',
    'Position.ActualZ': 'Z轴当前实际坐标',
    'Position.ActualR': 'R轴当前实际坐标',
    'Pallet.CurrentCode': '当前工作垛号',
    'Pallet.CurrentTotalLayers': '当前垛总层数',
    'Pallet.CurrentTotalBoxes': '当前垛总箱数',
    'Pallet.CurrentLayer': '当前已码层数',
    'Pallet.CurrentBox': '当前已码箱数',
    'Alarm.A.StopAlarms': 'A区停机报警位数组[0..100]',
    'Alarm.A.WarningAlarms': 'A区警告报警位数组[0..100]',
    'Alarm.B.StopAlarms': 'B区停机报警位数组[0..100]',
    'Alarm.B.WarningAlarms': 'B区警告报警位数组[0..100]',
    'Alarm.A.Dialog': 'A区模态报警弹窗请求',
    'Alarm.A.ConfirmBtn': 'A区报警弹窗“是”确认按钮',
    'Alarm.A.CancelBtn': 'A区报警弹窗“否”取消按钮',
    'Status.A.CurrentBoxCode': 'A区当前抓取箱号',
    'Alarm.B.Dialog': 'B区模态报警弹窗请求',
    'Alarm.B.ConfirmBtn': 'B区报警弹窗“是”确认按钮',
    'Alarm.B.CancelBtn': 'B区报警弹窗“否”取消按钮',
    'Status.B.CurrentBoxCode': 'B区当前抓取箱号',
  },
}

/**
 * 结构化规则解析器：当点位未收录在精确映射表中时，按工业规范模式智能推导中文名称
 */
function parseByStructureRules(key: string): string | null {
  // 1. 任务交互区：Task.[A|B].xxx
  const taskMatch = /^Task\.([AB])\.(.+)$/.exec(key)
  if (taskMatch && taskMatch[1] && taskMatch[2]) {
    const area = taskMatch[1] === 'A' ? 'A区' : 'B区'
    const sub = taskMatch[2]
    const translatedSub = TERM_DICTIONARY[sub] ?? sub
    return `${area}任务-${translatedSub}`
  }

  // 2. IO 输入区：IO.[A|B].Input.xxx
  const ioInputMatch = /^IO\.([AB])\.Input\.(.+)$/.exec(key)
  if (ioInputMatch && ioInputMatch[1] && ioInputMatch[2]) {
    const area = ioInputMatch[1] === 'A' ? 'A区' : 'B区'
    const sub = ioInputMatch[2]
    // 垛台输入判断，如 A101.Confirm
    const stationMatch = /^([AB]\d{3})\.(.+)$/.exec(sub)
    if (stationMatch && stationMatch[1] && stationMatch[2]) {
      const station = stationMatch[1]
      const action = stationMatch[2]
      const translatedAction = TERM_DICTIONARY[action] ?? action
      return `${station}垛位-${translatedAction}`
    }
    // 备用输入
    if (/^Spare\d+$/i.test(sub)) {
      return `${area}备用输入${sub.replace(/\D/g, '')}`
    }
    const translatedSub = TERM_DICTIONARY[sub] ?? sub
    return `${area}输入-${translatedSub}`
  }

  // 3. IO 输出区：IO.[A|B].Output.xxx
  const ioOutputMatch = /^IO\.([AB])\.Output\.(.+)$/.exec(key)
  if (ioOutputMatch && ioOutputMatch[1] && ioOutputMatch[2]) {
    const area = ioOutputMatch[1] === 'A' ? 'A区' : 'B区'
    const sub = ioOutputMatch[2]
    // 电磁阀判断，如 SuctionValve1
    const valveMatch = /^SuctionValve(\d+)$/.exec(sub)
    if (valveMatch && valveMatch[1]) {
      return `${area}吸盘电磁阀${valveMatch[1]}`
    }
    if (/^Spare\d+$/i.test(sub)) {
      return `${area}备用输出${sub.replace(/\D/g, '')}`
    }
    const translatedSub = TERM_DICTIONARY[sub] ?? sub
    return `${area}输出-${translatedSub}`
  }

  // 4. 运动与示教参数：MotionParams.xxx
  const motionMatch = /^MotionParams\.(.+)$/.exec(key)
  if (motionMatch && motionMatch[1]) {
    const sub = motionMatch[1]
    const translatedSub = TERM_DICTIONARY[sub] ?? sub
    return `运动参数-${translatedSub}`
  }

  // 5. 手动控制：ManualControl.xxx
  const manualMatch = /^ManualControl\.(.+)$/.exec(key)
  if (manualMatch && manualMatch[1]) {
    const sub = manualMatch[1]
    const translatedSub = TERM_DICTIONARY[sub] ?? sub
    return `手动控制-${translatedSub}`
  }

  // 6. 坐标区：Position.A.ActualX 或 Position.ActualX
  const posMatch = /^Position\.(?:([AB])\.)?(.+)$/.exec(key)
  if (posMatch && posMatch[2]) {
    const area = posMatch[1] ? `${posMatch[1]}区` : ''
    const axis = posMatch[2].replace(/Actual/i, '')
    return `${area}${axis}轴实时位置`
  }

  // 7. 报警区：Alarm.[A|B].xxx
  const alarmMatch = /^Alarm\.([AB])\.(.+)$/.exec(key)
  if (alarmMatch && alarmMatch[1] && alarmMatch[2]) {
    const area = alarmMatch[1] === 'A' ? 'A区' : 'B区'
    const sub = alarmMatch[2]
    const translatedSub = TERM_DICTIONARY[sub] ?? sub
    return `${area}报警-${translatedSub}`
  }

  // 8. 状态区：Status.xxx
  const statusMatch = /^Status\.(.+)$/.exec(key)
  if (statusMatch && statusMatch[1]) {
    const sub = statusMatch[1]
    const translatedSub = TERM_DICTIONARY[sub] ?? sub
    return `状态-${translatedSub}`
  }

  return null
}

/**
 * 解析点位的标准规范中文名称
 *
 * @param pointKey 点位英文唯一键名 (如 Task.A.PickCoordX, IO.A.Input.Start)
 * @param profileId 设备 Profile 标识 (如 PalletizerRobot.V1)
 * @param customName 用户在配置中显式指定的自定义名称
 * @returns 规范的中文业务名称
 */
export function resolvePointChineseName(pointKey: string, profileId?: string, customName?: string): string {
  // 1. 若已有用户自定义显式配置的中文名称，且不等于点位 Key 自身，则优先采用
  if (customName && typeof customName === 'string' && customName.trim().length > 0) {
    const trimmed = customName.trim()
    if (trimmed !== pointKey) {
      return trimmed
    }
  }

  // 2. 查找精确 Profile 点位表
  if (profileId && EXACT_PROFILE_POINT_NAMES[profileId]?.[pointKey]) {
    return EXACT_PROFILE_POINT_NAMES[profileId][pointKey]
  }

  // 3. 查找全局通用映射表
  if (COMMON_POINT_NAMES[pointKey]) {
    return COMMON_POINT_NAMES[pointKey]
  }

  // 4. 尝试跨所有 Profile 匹配
  for (const pId of Object.keys(EXACT_PROFILE_POINT_NAMES)) {
    const profileMap = EXACT_PROFILE_POINT_NAMES[pId]
    if (profileMap && profileMap[pointKey]) {
      return profileMap[pointKey]
    }
  }

  // 5. 模式匹配结构化规则解析器
  const parsedByRules = parseByStructureRules(pointKey)
  if (parsedByRules) {
    return parsedByRules
  }

  // 6. 词汇字典直接翻译
  if (TERM_DICTIONARY[pointKey]) {
    return TERM_DICTIONARY[pointKey]
  }

  // 7. 自定义点位（如 CustomPoint_1）
  if (/^CustomPoint(_\d+)?$/i.test(pointKey)) {
    const suffix = pointKey.replace(/^CustomPoint_?/i, '')
    return suffix ? `自定义点位 ${suffix}` : '自定义点位'
  }

  // 兜底：若仍未匹配，返回分段美化中文提示或原键名
  return pointKey
}
