-- 0051: 抓取位到位关联与放料层内箱序持久化
--
-- 背景：
-- 1. 机械手状态 10（取料完成）的信号只携带任务 ID 与区域，不带抓取位到位周期。
--    若任务不持久化该关联，取料完成时无法回写输送线 PickDone，取料握手无法收尾。
-- 2. place_tasks 未持久化 LayerSequence，进程重启后 TargetBox 会从层内箱序退化为全托序号，
--    机械手正确回显层内箱序也会被镜像校验拒绝。
--
-- 本迁移只新增可空列，不改写既有数据；历史任务读回后保持原语义（缺省按全托序号回显）。

ALTER TABLE pick_tasks ADD COLUMN arrival_station_point TEXT NULL;
ALTER TABLE pick_tasks ADD COLUMN arrival_cycle_id TEXT NULL;

ALTER TABLE place_tasks ADD COLUMN layer_sequence INTEGER NULL;
