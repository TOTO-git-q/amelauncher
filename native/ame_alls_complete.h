#pragma once
// Auto-verified complete 669/669 amdaemon_api silicon-boundary tail
// Every signature derived directly from stock AMDaemon.NET.dll metadata.

extern "C" void* WINAPI abaas_Log_getRootPath() {  return (void*)L""; }
extern "C" int32_t WINAPI abaas_Log_getUploadingFileCount() {  return 0; }
extern "C" uint8_t WINAPI abaas_Log_isAvailable() {  return 0; }
extern "C" uint8_t WINAPI abaas_Log_isServerAlive() {  return 0; }
extern "C" uint8_t WINAPI abaas_Log_isUploading() {  return 0; }
extern "C" uint8_t WINAPI abaas_Log_putErrorMessage(const wchar_t* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI AimeCampaignCountLimit_get() {  return 0; }
extern "C" uint32_t WINAPI AimeCampaignInfo_id_get(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI AimeCampaignInfo_MaxNameLength_get() {  return 0; }
extern "C" void* WINAPI AimeCampaignInfo_name_get(void* p0) { (void)p0; return (void*)L""; }
extern "C" uint64_t WINAPI AimeCampaignInfo_noticeTime_get(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI AimeCampaignInfo_openTimeRange_begin_get(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI AimeCampaignInfo_openTimeRange_end_get(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI AimeCampaignInfo_rewardTimeRange_begin_get(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI AimeCampaignInfo_rewardTimeRange_end_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI AimeCampaignProgress_bits_get(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimeCampaignProgress_entry_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI AimeCampaignProgress_id_get(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI AimeErrorId_getCategory(int32_t p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI AimeId_makeInvalid() { return 0xFFFFFFFFu; }
extern "C" uint8_t WINAPI AimeId_valid(uint32_t p0) { return (p0 != 0u && p0 != 0xFFFFFFFFu) ? 1 : 0; }
extern "C" void* WINAPI AimePay_getActivatedLocationInfo() {  return &g_allsDummyHandle; }
extern "C" void* WINAPI AimePay_getCurrentLocationInfo() {  return &g_allsDummyHandle; }
extern "C" void* WINAPI AimePay_getDealResult(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI AimePay_getDealResultCount() {  return 0; }
extern "C" void* WINAPI AimePay_getDealSummary(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI AimePay_getDealSummaryCount() {  return 0; }
extern "C" void* WINAPI AimePay_getOperation() {  return &g_allsDummyHandle; }
extern "C" uint8_t WINAPI AimePay_isActivated() {  return 0; }
extern "C" uint8_t WINAPI AimePay_isAvailable() {  return 0; }
extern "C" int32_t WINAPI AimePayCheckInPinCodeLength_get() {  return 0; }
extern "C" void WINAPI AimePayDealResult_getAccessCode(void* p0, uint8_t* p1, int32_t p2) { (void)p0; (void)p1; (void)p2; }
extern "C" int32_t WINAPI AimePayDealResult_getAmount(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI AimePayDealResult_getErrorCode(void* p0) { (void)p0; return (void*)L""; }
extern "C" uint32_t WINAPI AimePayDealResult_getItemCount(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI AimePayDealResult_getItemId(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" uint64_t WINAPI AimePayDealResult_getReceiptId(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI AimePayDealResult_getStatus(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI AimePayDealResult_getTime(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayDealResult_valid(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI AimePayDealSummary_getAmount(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI AimePayDealSummary_getCount(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI AimePayDealSummary_getDate(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI AimePayLocationInfo_getCompanyName(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI AimePayLocationInfo_getName(void* p0) { (void)p0; return (void*)L""; }
extern "C" uint8_t WINAPI AimePayLocationInfo_valid(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_acceptConfirm(void* p0, const wchar_t* p1) { (void)p0; (void)p1; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_activate(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_canAddCoin(void* p0, int32_t p1, uint32_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_cancel(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_canOperateDeal(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_checkDisplay(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_deactivate(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI AimePayOperation_getConfirm(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI AimePayOperation_getDealResult(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI AimePayOperation_getUserSetting(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" uint8_t WINAPI AimePayOperation_hasConfirm(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_hasDealResult(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_isBusy(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_isCancellable(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_isDealAvailable(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_isErrorOccurred(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_payAmount(void* p0, uint32_t p1, uint8_t* p2, int32_t p3, const wchar_t* p4, uint32_t p5, int64_t p6) { (void)p0; (void)p1; (void)p2; (void)p3; (void)p4; (void)p5; (void)p6; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_payToCoin(void* p0, int32_t p1, uint32_t p2, uint8_t* p3, int32_t p4, uint32_t p5) { (void)p0; (void)p1; (void)p2; (void)p3; (void)p4; (void)p5; return 0; }
extern "C" uint8_t WINAPI AimePayOperation_requestUserSetting(void* p0, uint32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" uint8_t WINAPI AimePayUserSetting_canSkipAimeHold(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI AimePayUserSetting_getAimeId(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayUserSetting_isCreditCardAvailable(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI AimePayUserSetting_valid(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI allnet_Accounting_getBackgroundReportTime() {  return 0; }
extern "C" int32_t WINAPI allnet_Accounting_getMode() {  return 0; }
extern "C" void* WINAPI allnet_Accounting_getPlayCountItem(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI allnet_Accounting_getPlayer(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI allnet_Accounting_getPlayerCount() {  return 0; }
extern "C" uint64_t WINAPI allnet_Accounting_getReportTime() {  return 0; }
extern "C" int64_t WINAPI allnet_Accounting_getSpanUntilReport() {  return 0; }
extern "C" uint8_t WINAPI allnet_Accounting_isAvailable() {  return 0; }
extern "C" uint8_t WINAPI allnet_Accounting_isLogFull() {  return 0; }
extern "C" uint8_t WINAPI allnet_Accounting_isNearFullEnabled() {  return 0; }
extern "C" uint8_t WINAPI allnet_Accounting_isPlayable() {  return 0; }
extern "C" uint8_t WINAPI allnet_Accounting_isReporting() {  return 0; }
extern "C" uint8_t WINAPI allnet_Accounting_setNearFullEnabled(uint8_t p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI allnet_AccountingPlayCountItem_count_get(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI allnet_AccountingPlayCountItem_month_get(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI allnet_AccountingPlayCountItem_toString(void* p0, int32_t p1) { (void)p0; (void)p1; return (void*)L""; }
extern "C" uint8_t WINAPI allnet_AccountingPlayCountItem_valid(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI allnet_AccountingUnit_accountItem(void* p0, int32_t p1, int32_t p2, int32_t p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0; }
extern "C" uint32_t WINAPI allnet_AccountingUnit_beginPlay(void* p0, int32_t p1, int32_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint8_t WINAPI allnet_AccountingUnit_canBeginPlay(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI allnet_AccountingUnit_continuePlay(void* p0, uint32_t p1, int32_t p2, int32_t p3, int32_t p4, int32_t p5, int32_t p6) { (void)p0; (void)p1; (void)p2; (void)p3; (void)p4; (void)p5; (void)p6; return 0; }
extern "C" uint8_t WINAPI allnet_AccountingUnit_endPlay(void* p0, uint32_t p1, int32_t p2, int32_t p3, int32_t p4) { (void)p0; (void)p1; (void)p2; (void)p3; (void)p4; return 0; }
extern "C" int32_t WINAPI allnet_AccountingUnit_getItemCountLimit() {  return 0; }
extern "C" int32_t WINAPI allnet_AccountingUnit_getKindCodeLimit() {  return 0; }
extern "C" int32_t WINAPI allnet_AccountingUnit_getMaxGeneralIdLength() {  return 0; }
extern "C" int32_t WINAPI allnet_AccountingUnit_getQuantityLimit() {  return 0; }
extern "C" int32_t WINAPI allnet_AccountingUnit_getStatusCodeLimit() {  return 0; }
extern "C" uint8_t WINAPI allnet_AccountingUnit_putGeneralId(void* p0, int32_t p1, const wchar_t* p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint8_t WINAPI allnet_AccountingUnit_putQuantity(void* p0, int32_t p1, int32_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" int32_t WINAPI allnet_MaxWiFiUnitCount_get() {  return 0; }
extern "C" void WINAPI allnet_WiFi_clearUnitCache() {  }
extern "C" void* WINAPI allnet_WiFi_getUnit(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI allnet_WiFi_getUnitCount() {  return 0; }
extern "C" uint8_t WINAPI allnet_WiFi_isAvailable() {  return 0; }
extern "C" uint8_t WINAPI allnet_WiFi_isUnitCacheSaved() {  return 0; }
extern "C" void WINAPI allnet_WiFi_saveUnitCache() {  }
extern "C" int32_t WINAPI allnet_WiFiUnit_getAccessCount(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI allnet_WiFiUnit_getAuthGoodText(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI allnet_WiFiUnit_getFirmVersion(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI allnet_WiFiUnit_getMasterSerial(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI allnet_WiFiUnit_getSerial(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI allnet_WiFiUnit_getServerAliveText(void* p0) { (void)p0; return (void*)L""; }
extern "C" uint8_t WINAPI allnet_WiFiUnit_isAuthGood(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI allnet_WiFiUnit_isCache(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI allnet_WiFiUnit_isServerAlive(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI allnet_WiFiUnit_valid(void* p0) { (void)p0; return 0; }
extern "C" double WINAPI AnalogInput_getDelta(void* p0, const wchar_t* p1, double p2, double p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0.0; }
extern "C" double WINAPI AnalogInput_getValue(void* p0, const wchar_t* p1, double p2, double p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0.0; }
extern "C" double WINAPI AnalogOutput_getCurrentValue(void* p0, const wchar_t* p1, double p2, double p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0.0; }
extern "C" void WINAPI AnalogOutput_setValue(void* p0, const wchar_t* p1, double p2, double p3, double p4, uint8_t p5) { (void)p0; (void)p1; (void)p2; (void)p3; (void)p4; (void)p5; }
extern "C" uint8_t WINAPI Apm_exitGame(uint8_t p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI Apm_getLastGameExitReason() {  return 0; }
extern "C" uint8_t WINAPI Apm_startGame(uint32_t p0, const wchar_t* p1, uint8_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint16_t WINAPI BoardIO_getDipSwitchAppValue() {  return 0; }
extern "C" uint16_t WINAPI BoardIO_getDipSwitchBits() {  return 0; }
extern "C" uint16_t WINAPI BoardIO_getPushSwitchBits() {  return 0; }
extern "C" uint8_t WINAPI BoardIO_isDipSwitchOn(int32_t p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI BoardIO_isPushSwitchOn(int32_t p0) { (void)p0; return 0; }
extern "C" void* WINAPI Can_getPort(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI Can_getPortCount() {  return 0; }
extern "C" uint8_t WINAPI Can_isAvailable() {  return 0; }
extern "C" uint8_t WINAPI CanAck_exists(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI CanAck_getCommand(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI CanAck_getData(void* p0, uint8_t* p1, int32_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" int32_t WINAPI CanAck_getDataSize(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI CanAck_getErrorReport(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI CanAck_isError(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI CanPort_getTarget(void* p0, int32_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI CanPort_getTargetCount(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI CanTarget_getAck(void* p0, uint8_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" void* WINAPI CanTarget_getProperty(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI CanTarget_send(void* p0, uint8_t p1, uint8_t* p2, int32_t p3, uint8_t p4) { (void)p0; (void)p1; (void)p2; (void)p3; (void)p4; return &g_allsDummyHandle; }
extern "C" void* WINAPI CanTargetProperty_getCustomChip(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" uint16_t WINAPI CanTargetProperty_getFirmRevision(void* p0) { (void)p0; return 0; }
extern "C" uint16_t WINAPI CanTargetProperty_getFirmSum(void* p0) { (void)p0; return 0; }
extern "C" uint16_t WINAPI CanTargetProperty_getId(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI CanTargetProperty_getProduct(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI CanTargetProperty_getType(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI CanTargetProperty_valid(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI CreditBookkeeping_CoinChuteCount_get() {  return 0; }
extern "C" uint32_t WINAPI CreditBookkeeping_coinCredit_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI CreditBookkeeping_coins_get(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" uint32_t WINAPI CreditBookkeeping_eMoneyCoin_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI CreditBookkeeping_eMoneyCredit_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI CreditBookkeeping_serviceCredit_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI CreditBookkeeping_totalCoin_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI CreditBookkeeping_totalCredit_get(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI CreditSpecialDevice_isAvailable(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI CreditSpecialDevice_isLockoutOn(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI CreditSpecialDevice_lockout(void* p0, uint8_t p1) { (void)p0; (void)p1; return 0; }
extern "C" uint8_t WINAPI DefaultCanPacketPriority_get() {  return 0; }
extern "C" void* WINAPI dump_dumpAbaasLog(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpAime(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpAimePay(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpAll(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpAllFromBinary(uint8_t* p0, int32_t p1, int32_t p2) { (void)p0; (void)p1; (void)p2; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpAllnetAccounting(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpAllnetAuth(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpAppImage(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpBackup(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void WINAPI dump_dumpBinary(uint8_t* p0, int32_t p1) { (void)p0; (void)p1; }
extern "C" void* WINAPI dump_dumpBoardIO(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpCan(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpCommon(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpCredit(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpEMoney(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpError(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpInput(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpJvs(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpLanInstall(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpNetDelivery(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpNetwork(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpOutput(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpProcess(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpSequence(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpSystem(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpUsbDevice(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI dump_dumpUsbIO(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI dump_getDumpBinarySize() {  return 0; }
extern "C" void* WINAPI EMoney_getAvailableBrand(int32_t p0, uint8_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI EMoney_getAvailableBrandCount(uint8_t p0) { (void)p0; return 0; }
extern "C" void* WINAPI EMoney_getBrand(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI EMoney_getDealResult(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI EMoney_getDealResultCount() {  return 0; }
extern "C" void* WINAPI EMoney_getOperation() {  return &g_allsDummyHandle; }
extern "C" void* WINAPI EMoney_getReport(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI EMoney_getReportCount() {  return 0; }
extern "C" void* WINAPI EMoney_getTerminalId() {  return (void*)L""; }
extern "C" void* WINAPI EMoney_getTerminalSerial() {  return (void*)L""; }
extern "C" uint8_t WINAPI EMoney_isAuthCompleted() {  return 0; }
extern "C" uint8_t WINAPI EMoney_isAvailable() {  return 0; }
extern "C" uint8_t WINAPI EMoney_isBrandAvailable(int32_t p0, uint8_t p1) { (void)p0; (void)p1; return 0; }
extern "C" uint8_t WINAPI EMoney_isReporting() {  return 0; }
extern "C" uint8_t WINAPI EMoney_isServiceAlive() {  return 0; }
extern "C" void WINAPI EMoney_resetSoundHook() {  }
extern "C" uint8_t WINAPI EMoney_setSoundHook_check(void** p0, void** p1) { (void)p0; (void)p1; return 0; }
extern "C" void WINAPI EMoney_setSoundHook_done() {  }
extern "C" void WINAPI EMoney_setSoundHook_register() {  }
extern "C" void* WINAPI EMoneyBrand_getIconFilePath(void* p0) { (void)p0; return (void*)L""; }
extern "C" int32_t WINAPI EMoneyBrand_getId(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI EMoneyBrand_getName(void* p0) { (void)p0; return (void*)L""; }
extern "C" uint8_t WINAPI EMoneyBrand_hasBalance(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI EMoneyBrandIdCount_get() {  return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_authTerminal(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_canAddCoin(void* p0, int32_t p1, uint32_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_cancel(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_canOperateDeal(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_checkDisplay(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI EMoneyOperation_getResult(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" uint8_t WINAPI EMoneyOperation_hasResult(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_isBusy(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_isCancellable(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_isDealAvailable(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_isErrorOccurred(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_isHeldOver(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_payAmount(void* p0, int32_t p1, const wchar_t* p2, int32_t p3, uint32_t p4, uint8_t p5) { (void)p0; (void)p1; (void)p2; (void)p3; (void)p4; (void)p5; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_payAmount_check() {  return 0; }
extern "C" void WINAPI EMoneyOperation_payAmount_done() {  }
extern "C" uint8_t WINAPI EMoneyOperation_payToCoin(void* p0, int32_t p1, int32_t p2, uint32_t p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_removeTerminal(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyOperation_requestBalance(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI EMoneyReport_getAlarmAmount(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI EMoneyReport_getAlarmCount(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI EMoneyReport_getAmount(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI EMoneyReport_getCount(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI EMoneyReport_getTime(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyReport_isSucceeded(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI EMoneyResult_getAmount(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI EMoneyResult_getBalanceAfter(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI EMoneyResult_getBalanceBefore(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI EMoneyResult_getBrand(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI EMoneyResult_getCardNumber(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI EMoneyResult_getDealNumber(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI EMoneyResult_getStatus(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI EMoneyResult_getTime(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI EMoneyResult_valid(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI ErrorLog_findTimesItem(void* p0, int32_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" void* WINAPI ErrorLog_getHistoryItem(void* p0, int32_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI ErrorLog_getHistoryItemCount(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI ErrorLog_getSystemHistoryItem(void* p0, int32_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI ErrorLog_getSystemHistoryItemCount(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI ErrorLog_getTimesItem(void* p0, int32_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI ErrorLog_getTimesItemCount(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI ErrorNumberLimit_get() {  return 0; }
extern "C" int32_t WINAPI ErrorSubNumberLimit_get() {  return 0; }
extern "C" int32_t WINAPI ErrorTimesItem_number_get(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI ErrorTimesItem_times_get(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI Exception_getCategory(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI Exception_getFile(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI Exception_getFunction(void* p0) { (void)p0; return (void*)L""; }
extern "C" int32_t WINAPI Exception_getLine(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI Exception_getMessage(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI Exception_getStackTrace(void* p0) { (void)p0; return (void*)L""; }
extern "C" void* WINAPI Exception_toString(void* p0, uint8_t p1) { (void)p0; (void)p1; return (void*)L""; }
extern "C" int32_t WINAPI InputId_MaxSize_get() { return 24; } // real amdaemon_api: AMDaemon.NET InputId allows MaxSize-1 = 23 chars
extern "C" void* WINAPI Jvs_getNode(int32_t p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI Jvs_getNodeCount() {  return 0; }
extern "C" uint8_t WINAPI Jvs_isAvailable() {  return 0; }
extern "C" int32_t WINAPI JvsAnalogInput_getChannelCount(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI JvsAnalogInput_getValidBitCount(void* p0) { (void)p0; return 0; }
extern "C" uint16_t WINAPI JvsAnalogInput_getValue(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" uint64_t WINAPI JvsGeneralOutput_getCurrentBits(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI JvsGeneralOutput_MaxBitCount_get() {  return 0; }
extern "C" void WINAPI JvsGeneralOutput_resetBits(void* p0, uint8_t p1) { (void)p0; (void)p1; }
extern "C" void WINAPI JvsGeneralOutput_setBit(void* p0, int32_t p1, uint8_t p2, uint8_t p3) { (void)p0; (void)p1; (void)p2; (void)p3; }
extern "C" void WINAPI JvsGeneralOutput_setBits(void* p0, uint64_t p1, uint8_t p2) { (void)p0; (void)p1; (void)p2; }
extern "C" void* WINAPI JvsNode_getAnalogInput(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI JvsNode_getGeneralOutput(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI JvsNode_getRotaryInput(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI JvsNode_getSwitchInput(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI JvsRotaryInput_getChannelCount(void* p0) { (void)p0; return 0; }
extern "C" uint16_t WINAPI JvsRotaryInput_getValue(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" uint64_t WINAPI JvsSwitchInput_getPlayerBits(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI JvsSwitchInput_getPlayerCount(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI JvsSwitchInput_getPlayerFlipCount(void* p0, int32_t p1, int32_t p2, uint8_t p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0; }
extern "C" uint16_t WINAPI JvsSwitchInput_getSystemBits(void* p0) { (void)p0; return 0; }
extern "C" uint8_t WINAPI JvsSwitchInput_getSystemFlipCount(void* p0, int32_t p1, uint8_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint8_t WINAPI JvsSwitchInput_isPlayerOn(void* p0, int32_t p1, int32_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint8_t WINAPI JvsSwitchInput_isSystemOn(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI JvsSwitchInput_MaxPlayerBitCount_get() {  return 0; }
extern "C" int32_t WINAPI JvsSwitchInput_MaxSystemBitCount_get() {  return 0; }
// One cabinet is its own LAN-install / delivery server: stock amdaemon with dipsw1=1 loads
// config_server.json ("lan_install": { "enable": true, "server": true }). As a client (isServer 0)
// StartupProcess waits at "配信サーバーの探索" for a server broadcast that never comes, forever.
extern "C" int32_t WINAPI LanInstall_getServerCount() {  return 0; }
extern "C" uint8_t WINAPI LanInstall_isAvailable() {  return 1; }
extern "C" uint8_t WINAPI LanInstall_isClient() {  return 0; }
extern "C" uint8_t WINAPI LanInstall_isExitNeeded() {  return 0; }
extern "C" uint8_t WINAPI LanInstall_isServer() {  return 1; }
extern "C" uint32_t WINAPI MaxAimePayAmountCount_get() {  return 0; }
extern "C" int32_t WINAPI MaxAimePayDealResultCount_get() {  return 0; }
extern "C" int32_t WINAPI MaxAimePayDealSummaryCount_get() {  return 0; }
extern "C" int32_t WINAPI MaxAimePayErrorCodeLength_get() {  return 0; }
extern "C" int32_t WINAPI MaxAimePayItemIdLength_get() {  return 0; }
extern "C" int32_t WINAPI MaxCanPacketDataSize_get() {  return 0; }
extern "C" uint8_t WINAPI MaxCanPacketPriority_get() {  return 0; }
extern "C" uint32_t WINAPI MaxEMoneyAmountCount_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyBrandNameLength_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyCardNumberLength_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyDealNumberLength_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyDealResultCount_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyItemIdLength_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyReportCount_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyTerminalIdLength_get() {  return 0; }
extern "C" int32_t WINAPI MaxEMoneyTerminalSerialLength_get() {  return 0; }
extern "C" uint64_t WINAPI NetDeliveryAppImageInfo_creationTime_get(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI NetDeliveryAppImageInfo_progress_get(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI NetDeliveryAppImageInfo_status_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI NetDeliveryAppImageInfo_version_get(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI NetDeliveryOptionImageInfo_calcTotalProgress(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI NetDeliveryOptionImageInfo_optionalProgress_get(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" void* WINAPI NetDeliveryOptionImageInfo_progress_get(void* p0) { (void)p0; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI NetDeliveryOptionImageInfo_status_get(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI NetDeliveryProgress_current_get(void* p0) { (void)p0; return 0; }
extern "C" float WINAPI NetDeliveryProgress_toPercentage(void* p0) { (void)p0; return 0.0f; }
extern "C" int32_t WINAPI NetDeliveryProgress_total_get(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI NetDeliveryStatus_toString(int32_t p0, uint8_t p1) { (void)p0; (void)p1; return (void*)L""; }
extern "C" uint8_t WINAPI NetDeliveryTimeInfo_existsImage(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI NetDeliveryTimeInfo_order_get(void* p0) { (void)p0; return 0; }
extern "C" uint64_t WINAPI NetDeliveryTimeInfo_release_get(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI NetworkTestItem_toString(int32_t p0) { (void)p0; return (void*)L""; }
extern "C" int32_t WINAPI OutputId_MaxSize_get() { return 24; } // real amdaemon_api: AMDaemon.NET OutputId allows MaxSize-1 = 23 chars
extern "C" uint32_t WINAPI SequenceBookkeeping_averagePlayTime_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI SequenceBookkeeping_longestPlayTime_get(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI SequenceBookkeeping_MaxTimeHistogramCount_get() {  return 0; }
extern "C" uint32_t WINAPI SequenceBookkeeping_numberOfGames_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI SequenceBookkeeping_playTime_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI SequenceBookkeeping_shortestPlayTime_get(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI SequenceBookkeeping_timeHistogram_get(void* p0, int32_t p1) { (void)p0; (void)p1; return &g_allsDummyHandle; }
extern "C" int32_t WINAPI SequenceBookkeeping_timeHistogramCount_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI SequenceBookkeeping_totalTime_get(void* p0) { (void)p0; return 0; }
extern "C" void* WINAPI TestResult_toString(int32_t p0) { (void)p0; return (void*)L""; }
extern "C" int32_t WINAPI TimeHistogramItem_count_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI TimeHistogramItem_timeRangeMax_get(void* p0) { (void)p0; return 0; }
extern "C" uint32_t WINAPI TimeHistogramItem_timeRangeMin_get(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI UsbDevice_getLastReconnectResult() {  return 0; }
extern "C" uint8_t WINAPI UsbDevice_isReconnectBusy() {  return 0; }
extern "C" uint8_t WINAPI UsbDevice_startReconnect(uint16_t p0, uint16_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI UsbIOAnalogInput_getChannelCount(void* p0) { (void)p0; return 0; }
extern "C" int32_t WINAPI UsbIOAnalogInput_getValidBitCount(void* p0) { (void)p0; return 0; }
extern "C" uint16_t WINAPI UsbIOAnalogInput_getValue(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI UsbIORotaryInput_getChannelCount(void* p0) { (void)p0; return 0; }
extern "C" uint16_t WINAPI UsbIORotaryInput_getValue(void* p0, int32_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI UsbIOUniqueInput_get(void* p0, uint8_t p1, uint8_t* p2, int32_t p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0; }
extern "C" int32_t WINAPI UsbIOUniqueInput_get_dataSize(void* p0, uint8_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI UsbIOUniqueInput_getRaw(void* p0, uint8_t* p1, int32_t p2) { (void)p0; (void)p1; (void)p2; return 0; }
extern "C" uint8_t WINAPI UsbIOUniqueInput_isSupported(void* p0, uint8_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI UsbIOUniqueInput_RawDataSize_get() {  return 0; }
extern "C" int32_t WINAPI UsbIOUniqueOutput_getCurrent(void* p0, uint8_t p1, uint8_t* p2, int32_t p3) { (void)p0; (void)p1; (void)p2; (void)p3; return 0; }
extern "C" uint8_t WINAPI UsbIOUniqueOutput_isSupported(void* p0, uint8_t p1) { (void)p0; (void)p1; return 0; }
extern "C" int32_t WINAPI UsbIOUniqueOutput_MaxDataSize_get() {  return 0; }
extern "C" void* WINAPI UsbIOUniqueOutput_set(void* p0, uint8_t p1, uint8_t* p2, int32_t p3) { (void)p0; (void)p1; (void)p2; (void)p3; return &g_allsDummyHandle; }
