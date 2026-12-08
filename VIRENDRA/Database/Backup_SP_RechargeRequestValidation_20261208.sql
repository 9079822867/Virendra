CREATE PROC [dbo].[SP_RechargeRequestValidation]
(  @UserId int=0
  ,@MobileNo varchar(50)=null
  ,@Amount decimal(10,2)=0
  ,@OpId int=0
  ,@CircleId int=0
  ,@RefTxnId varchar(50)=null
  ,@IPAddress varchar(50)=null
  ,@ErrorCode int=1 output
  ,@ErrorDesc varchar(50)=null output
  ,@Log nvarchar(250)=null output
  ,@SerialCircleCode varchar(10)=null output
  ,@SerialCircleId int=0 output
  ,@SwitchTypeId int=2 output
  ,@DebitAmount decimal(10,2) =0 output
  ,@Api1 int=0 output
  ,@Api2 int=0 output
  ,@Api3 int=0 output
  ,@OpTypeId int =0 output
  ,@CommAmount decimal(10,2) =0 output
)
AS
BEGIN
set @Log =', sp-begin'

DECLARE @IsActive bit=0, 
		@LoginIP varchar(50)=null,
		@PackageId int=0,@BlockAmount decimal(18,4)=0.00,
	@apiname varchar(100), @failed bit=0, @Offline bit=0, @pross bit=0,@WalletType int

--select @apiname=ApiName from View_ApiListWithBalance where Id=(select coalesce(API1_Id,API2_Id,API3_Id,0) from Operator where Id=@OpId)

select @apiname=ApiName from ApiSource where Id=(select coalesce(API1_Id,API2_Id,API3_Id,0) from Operator where Id=@OpId)
select @SwitchTypeId= SwitchTypeId, @api1=API1_Id, @api2=API2_Id, @api3=API3_Id,@OpTypeId=OpTypeId from Operator where Id=@OpId
set @WalletType=1--isnull((select WalletTypeId from operatortype where Id=@OpTypeId),1)
			
set @DebitAmount =@Amount

if(@SwitchTypeId=2 and @apiname like '%Failed%' and @apiname like '%default%')
	set @failed=1
else if(@SwitchTypeId=2 and  @apiname like '%Offline%' and @apiname like '%default%')
	set @Offline=1
else if(@SwitchTypeId=2 and @apiname like '%Processing%' and @apiname like '%default%')
    set @pross=1


if(not exists(select Id from [User] where Id=@UserId))
begin
  set @ErrorCode =1
  set @ErrorDesc ='Authentication Failed!'
  set @Log+=', auth_fail'
end
else if(len(@RefTxnId)>30)
	begin
	  set @ErrorCode =22
      set @ErrorDesc = 'Invalid Request-Id(max 30 digits allowed)'
	   set @Log+=', Invalid Request-Id(max 30 digits allowed)'
	end	
else 
begin
	select  @IsActive=IsActive,@LoginIP=LoginIP,@PackageId=PackageId  from [User] where Id=@UserId
	

	if(@IsActive=0)
	begin
	  set @ErrorCode =17
      set @ErrorDesc ='User Not Active!'
	  set @Log+=', UserNotActive'
	end
	--else if(not (@LoginIP like '%'+@IpAddress+'%' or  @LoginIP like '%*%'))
	--begin
	--  set @ErrorCode =18
 --     set @ErrorDesc ='Invalid Request From IP '+@IpAddress
	--end
    else if(exists(select Id from Recharge where UserId = @UserId and CustomerNo= @MobileNo and Amount=@amount and StatusId in(1,3) and datediff(minute, requesttime, getdate())<=5))
	begin
	set @ErrorCode =21
    set @ErrorDesc = 'Frequent Request.'
	set @Log+=', Frequent Request'
	end
	else if( @Offline=1)
	begin
	 set @ErrorCode =100
     set @ErrorDesc = 'Operator Service Down.'
	  set @Log+=', DefaultOffline'
	end
	else if(not @Offline=1 and exists(select Id from Recharge where UserId = @UserId and UserTxnId= @RefTxnId))
	begin
	  set @ErrorCode =16
      set @ErrorDesc = 'Duplicate Request!'
	   set @Log+=', DuplicateRequest'
	end		
	else 
	begin

	Declare @IsCirclePack bit=0, @DailyLimit decimal(18,2)=0, @UsedLimit decimal(18,2)=0,  @IsValidLimit bit=1
	if(not @Offline=1)
	begin
		Declare @Comm decimal(10,2)=0, @AmtTypeId int=5, @CommTypeId int=2, @UserBalc decimal(18,2)=0

		if(exists(select Id from PackageComm where OpId=@OpId and PackId=@PackageId))
		begin
			select @Comm =isnull(CommAmt,0), 
			@AmtTypeId=AmtTypeId, 
			@CommTypeId=CommTypeId, 
			@IsCirclePack=coalesce(IsCirclePack,0),
			@DailyLimit=coalesce(DailyLimit,0),  
			@UsedLimit=coalesce(UsedLimit,0)  
			from PackageComm 
			where OpId=@OpId and PackId=@PackageId	
				    
			select @DebitAmount = dbo.Fn_GetDebitAmount(@OpId,@Amount,@Comm,@AmtTypeId,@CommTypeId)

			if(@IsCirclePack=0 and @DailyLimit>0)
			begin
			if(not ((@DailyLimit-@UsedLimit)> @DebitAmount))
			begin
			set @IsValidLimit=0
			end
			end
		end
			--if(@WalletType=2)
			--select top(1) @UserBalc = Cl_Bal from BillTxnLedger where UserId=@UserId order by Id desc
			--else
			select top(1) @UserBalc = Cl_Bal from TxnLedger where UserId=@UserId order by Id desc

     end 
	set @BlockAmount=isnull((select top(1) UserBalLock from userprofile where Userid=@UserID),0)
	if(not @Offline=1 and @UserBalc-@BlockAmount<@DebitAmount)
		begin
		set @ErrorCode =9
        set @ErrorDesc ='Insufficient Balance'
		set @Log+=', userLowBalc'
		end
		else if(@IsValidLimit=0)	
		begin
		set @ErrorCode =28
		set @ErrorDesc = 'Error-28, Contact to Administrator'
		set @Log+=', Operator Limit Exceeded'
		end
		else
		begin
		set @Log+=', getswitch_api_optype'
		    if(@Offline=1)
		      set @ErrorCode=100
			else if(@Failed=1)
			  set @ErrorCode=101
			else
			  set @ErrorCode=0
			--declare @opName varchar(50), @OpCode varchar(10), @IsSwitch bit
			
			
			--if(@CircleId>0)
			--begin
			--select @SerialCircleId=Id, @SerialCircleCode=CircleCode from Circle where Id=@CircleId

			--end
			--else if(exists(select CircleId from OperatorSerial where Series=LEFT(@MobileNo,4)))
			--begin
			--set @Log+=', getcircle'
			--select @SerialCircleId=CircleId ,@CircleId=CircleId from OperatorSerial where Series=LEFT(@MobileNo,4)
			--select @SerialCircleCode=CircleCode from Circle where Id=@SerialCircleId
			--end


			
				declare @blockroute int=0, @blockroutetype int =0, @blockroutestatus int=0

				select top(1) @blockroute=Id, @blockroutetype=SettingTypeId, @blockroutestatus=SendStatusId from BlockRoute
						where  ((Amounts is not null and @Amount in (select cast(ivalue as int) from dbo.DelimitedSplit8K(Amounts,',') where ivalue is not null)) or
							  (AmountRanges is not null and exists(select * from dbo.DelimitedSplit8K(AmountRanges,',') x where x.ivalue is not null and @Amount between cast(SUBSTRING(x.ivalue, 0, charindex('-',x.ivalue)) as bigint) and  cast(SUBSTRING(x.ivalue, charindex('-',x.ivalue)+1,len(x.ivalue) ) as bigint)) )) AND
							  (UserFilter is null or UserFilter='All' or @UserId in (select ivalue from dbo.DelimitedSplit8K(UserFilter,',') where ivalue is not null)) AND
							  (CircleFilter is null or CircleFilter='All' or @CircleId in (select ivalue from dbo.DelimitedSplit8K(CircleFilter,',') where ivalue is not null)) AND
							  (OpFilter is null or  OpFilter='All' or  @OpId in (select ivalue from dbo.DelimitedSplit8K(OpFilter,',') where ivalue is not null))
						order by SettingTypeId

				if((@blockroutetype=1 or @blockroutetype=0)and @blockroute>0)
				begin
				set @ErrorCode =103
				set @ErrorDesc ='Service Down.'
				set @Log= concat(@Log,', RouteBlocked')
				end
				else if(@blockroutetype=2 and @blockroute>0)
				begin
				set @ErrorCode =104
				set @ErrorDesc =isnull(nullif(@blockroutestatus,0),2)
				set @Log= concat(@Log,', Recharge Callback Thread')
				end

			set @Log+=',-done'
		end
	
	end
	
end
	set @Log+=', sp-end'
END